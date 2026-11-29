using System.ClientModel;
using System.ClientModel.Primitives;
using System.Collections.Concurrent;
using ChatWithCode.Core.Abstractions;
using ChatWithCode.Core.Domain;
using OpenAI;
using OpenAI.Chat;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace ChatWithCode.AzureOpenAI;

/// <summary>
/// Clients for servers with an OpenAI-compatible API: vLLM, OpenAI, OpenRouter, Ollama, LM Studio, TGI, …
/// The base URL is the API root, e.g. http://vllm-chat:8000/v1.
/// </summary>
internal static class OpenAICompatibleClient
{
    public static OpenAIClient Create(Uri baseUrl, string? apiKey, HttpClient? transport)
    {
        var options = new OpenAIClientOptions
        {
            Endpoint = baseUrl,
            RetryPolicy = new ClientRetryPolicy(maxRetries: 4),
            // Self-hosted models can be slow to produce long answers or embed big batches.
            NetworkTimeout = TimeSpan.FromMinutes(5),
        };
        if (transport is not null)
        {
            options.Transport = new HttpClientPipelineTransport(transport);
        }

        // vLLM started without --api-key ignores the header, but the SDK needs a value.
        return new OpenAIClient(new ApiKeyCredential(string.IsNullOrWhiteSpace(apiKey) ? "not-needed" : apiKey), options);
    }

    /// <summary>A readable message for a failed request, with the most likely fix for vLLM.</summary>
    public static InvalidOperationException Translate(ClientResultException ex, string role, Uri baseUrl, string model) =>
        Explain(ex.Status, ex.Message, role, baseUrl, model, ex);

    public static InvalidOperationException Explain(int status, string message, string role, Uri baseUrl, string model, Exception? ex) => status switch
    {
        0 => new InvalidOperationException(
            $"Couldn't reach the {role} server at {baseUrl}. Check the address (it ends in /v1 for vLLM) and that the server is running.", ex),
        401 or 403 => new InvalidOperationException(
            $"The {role} server at {baseUrl.Host} refused the API key. Use the key the server was started with (vLLM --api-key), or none if it has no key.", ex),
        404 => new InvalidOperationException(
            $"The {role} server at {baseUrl.Host} doesn't serve a model named '{model}'. Use the exact name it serves " +
            $"(vLLM: --served-model-name, or the model path); {baseUrl.ToString().TrimEnd('/')}/models lists them.", ex),
        400 when ContextLengthError(message) => new InvalidOperationException(role == "embedding"
            ? $"Some code was longer than '{model}' accepts. Set the embedding model's maximum input (tokens) in the settings to its limit (vLLM --max-model-len), then re-index."
            : $"The question with its code was longer than '{model}' accepts. Ask about fewer repositories, or start the server with a longer context (vLLM --max-model-len).", ex),
        429 or 503 => new InvalidOperationException($"The {role} server is busy. Try again in a minute.", ex),
        _ => new InvalidOperationException($"The {role} server at {baseUrl.Host} returned an error ({status}): {Brief(message)}", ex),
    };

    private static bool ContextLengthError(string message) =>
        message.Contains("maximum context length", StringComparison.OrdinalIgnoreCase) ||
        message.Contains("context length", StringComparison.OrdinalIgnoreCase) ||
        message.Contains("too long", StringComparison.OrdinalIgnoreCase) ||
        message.Contains("max_model_len", StringComparison.OrdinalIgnoreCase);

    private static string Brief(string message) => message.Length > 300 ? message[..300] + "…" : message;
}

/// <summary>Streams answers from a chat model on an OpenAI-compatible server.</summary>
public sealed class OpenAICompatibleChatModel : IChatModel
{
    private readonly ChatClient _chat;
    private readonly Uri _baseUrl;
    private readonly string _model;

    internal OpenAICompatibleChatModel(OpenAIClient client, Uri baseUrl, string model)
    {
        _chat = client.GetChatClient(model);
        _baseUrl = baseUrl;
        _model = model;
    }

    public IAsyncEnumerable<ChatDelta> StreamAsync(ChatRequest request, CancellationToken cancellationToken) =>
        ChatStreaming.StreamAsync(_chat, request, ex => OpenAICompatibleClient.Translate(ex, "chat", _baseUrl, _model), cancellationToken);
}

public sealed class OpenAICompatibleChatModelFactory(HttpClient? transport = null) : IChatModelFactory
{
    public IChatModel Create(EffectiveModelSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (settings.ChatProvider != ModelProviderKind.OpenAICompatible)
        {
            throw new NotSupportedException($"Chat uses {settings.ChatProvider}, not an OpenAI-compatible server.");
        }

        if (string.IsNullOrWhiteSpace(settings.ChatDeployment))
        {
            throw SettingsIncompleteException.For(["chat model"]);
        }

        var baseUrl = settings.ChatBaseUrl ?? throw SettingsIncompleteException.For(["chat server address (OpenAI-compatible)"]);
        return new OpenAICompatibleChatModel(OpenAICompatibleClient.Create(baseUrl, settings.ChatApiKey, transport), baseUrl, settings.ChatDeployment);
    }
}

/// <summary>
/// Embeddings from a model on an OpenAI-compatible server, called directly over HTTP with
/// encoding_format "float", which every such server supports (the OpenAI SDK asks for base64, which
/// some don't). The index holds vectors of <see cref="TargetDimensions"/>: smaller vectors are padded
/// with zeros (which leaves cosine similarity unchanged), and models with bigger vectors are asked for
/// shorter ones (Matryoshka models such as Qwen3-Embedding support it); other models with bigger
/// vectors are refused with a clear message.
/// </summary>
public sealed class OpenAICompatibleEmbedder : IEmbedder, IEmbedderDetails
{
    /// <summary>The size of the index's vectors (the pgvector column and the Azure AI Search field).</summary>
    public const int TargetDimensions = 1536;

    /// <summary>Inputs per request; small enough for modest GPUs.</summary>
    public const int BatchSize = 32;

    private const int Attempts = 4;

    // What each model really returns, learned from the first response, so later batches go straight to the right request.
    private static readonly ConcurrentDictionary<string, int> NativeSizes = new(StringComparer.Ordinal);

    private readonly HttpClient _http;
    private readonly Uri _endpoint;
    private readonly Uri _baseUrl;
    private readonly string? _apiKey;
    private readonly string _model;

    internal OpenAICompatibleEmbedder(HttpClient http, Uri baseUrl, string? apiKey, string model, string modelId)
    {
        _http = http;
        _baseUrl = baseUrl;
        _endpoint = new Uri(baseUrl.ToString().TrimEnd('/') + "/embeddings");
        _apiKey = string.IsNullOrWhiteSpace(apiKey) ? null : apiKey;
        _model = model;
        ModelId = modelId;
    }

    public string ModelId { get; }

    public int Dimensions => TargetDimensions;

    /// <summary>The model's own vector size, once known.</summary>
    public int? NativeDimensions => NativeSizes.TryGetValue(ModelId, out var size) ? size : null;

    public async Task<IReadOnlyList<float[]>> EmbedAsync(IReadOnlyList<string> texts, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(texts);
        var results = new List<float[]>(texts.Count);
        for (var offset = 0; offset < texts.Count; offset += BatchSize)
        {
            var batch = texts.Skip(offset).Take(BatchSize).ToList();
            var shorten = NativeDimensions > TargetDimensions;
            var vectors = await RequestAsync(batch, shorten, cancellationToken);

            if (!shorten && vectors.Count > 0)
            {
                NativeSizes[ModelId] = vectors[0].Length;
                if (vectors[0].Length > TargetDimensions)
                {
                    vectors = await RequestAsync(batch, shorten: true, cancellationToken);
                    shorten = true;
                }
            }

            foreach (var vector in vectors)
            {
                results.Add(Fit(vector, shorten));
            }
        }

        return results;
    }

    private async Task<IReadOnlyList<float[]>> RequestAsync(List<string> batch, bool shorten, CancellationToken cancellationToken)
    {
        var payload = new Dictionary<string, object> { ["model"] = _model, ["input"] = batch, ["encoding_format"] = "float" };
        if (shorten)
        {
            payload["dimensions"] = TargetDimensions;
        }

        for (var attempt = 1; ; attempt++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, _endpoint) { Content = JsonContent.Create(payload) };
            if (_apiKey is not null)
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _apiKey);
            }

            HttpResponseMessage response;
            try
            {
                response = await _http.SendAsync(request, cancellationToken);
            }
            catch (HttpRequestException ex)
            {
                if (attempt < Attempts)
                {
                    await Task.Delay(Backoff(attempt), cancellationToken);
                    continue;
                }

                throw OpenAICompatibleClient.Explain(0, ex.Message, "embedding", _baseUrl, _model, ex);
            }

            using (response)
            {
                var status = (int)response.StatusCode;
                if (status is 429 or 502 or 503 or 504 && attempt < Attempts)
                {
                    await Task.Delay(Backoff(attempt), cancellationToken);
                    continue;
                }

                var body = await response.Content.ReadAsStringAsync(cancellationToken);
                if (!response.IsSuccessStatusCode)
                {
                    if (shorten && status is 400 or 422 && !body.Contains("length", StringComparison.OrdinalIgnoreCase))
                    {
                        throw TooLarge(NativeDimensions ?? 0, null);
                    }

                    throw OpenAICompatibleClient.Explain(status, body, "embedding", _baseUrl, _model, null);
                }

                return Parse(body, batch.Count);
            }
        }
    }

    private static TimeSpan Backoff(int attempt) => TimeSpan.FromSeconds(Math.Pow(2, attempt));

    private List<float[]> Parse(string body, int expected)
    {
        List<float[]> vectors;
        try
        {
            using var json = JsonDocument.Parse(body);
            vectors = json.RootElement.GetProperty("data").EnumerateArray()
                .Select((item, position) => (Index: item.TryGetProperty("index", out var i) ? i.GetInt32() : position, Item: item))
                .OrderBy(x => x.Index) // so vectors line up with inputs
                .Select(x => x.Item.GetProperty("embedding").EnumerateArray().Select(v => v.GetSingle()).ToArray())
                .ToList();
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or FormatException or InvalidOperationException)
        {
            // Not JSON, no "data", or numbers that aren't numbers (e.g. a base64 string).
            throw new InvalidOperationException(
                $"The embedding server at {_baseUrl.Host} returned a response that isn't OpenAI-style embeddings. " +
                $"Check that '{_model}' runs as an embedding model (vLLM --task embed).", ex);
        }

        if (vectors.Count != expected)
        {
            throw new InvalidOperationException($"The embedding server returned {vectors.Count} vectors for {expected} inputs.");
        }

        return vectors;
    }

    private float[] Fit(float[] vector, bool shortened)
    {
        if (vector.Length == 0)
        {
            throw new InvalidOperationException($"'{_model}' returned an empty vector. Check that the server runs it as an embedding model (vLLM --task embed).");
        }

        if (vector.Length == TargetDimensions)
        {
            return vector;
        }

        if (vector.Length > TargetDimensions || shortened)
        {
            throw TooLarge(vector.Length, null);
        }

        var padded = new float[TargetDimensions];
        Array.Copy(vector, padded, vector.Length);
        return padded;
    }

    private InvalidOperationException TooLarge(int size, Exception? inner) => new(
        $"'{_model}' makes {(size > 0 ? $"{size}-dimension" : "larger")} vectors, more than the {TargetDimensions} the index holds, and the server " +
        $"couldn't shorten them. Use an embedding model with at most {TargetDimensions} dimensions, or one that supports shorter vectors " +
        "(Matryoshka), such as Qwen3-Embedding.", inner);
}

public sealed class OpenAICompatibleEmbedderFactory(HttpClient? transport = null) : IEmbedderFactory
{
    // One shared client for the process, so connections are reused. Self-hosted models can be slow on big batches.
    private static readonly HttpClient SharedHttp = new() { Timeout = TimeSpan.FromMinutes(5) };

    public IEmbedder Create(EffectiveModelSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (settings.EmbeddingProvider != ModelProviderKind.OpenAICompatible)
        {
            throw new NotSupportedException($"Embeddings use {settings.EmbeddingProvider}, not an OpenAI-compatible server.");
        }

        var baseUrl = settings.EmbeddingBaseUrl ?? throw SettingsIncompleteException.For(["embedding server address (OpenAI-compatible)"]);
        return new OpenAICompatibleEmbedder(transport ?? SharedHttp, baseUrl, settings.EmbeddingApiKey, settings.EmbeddingDeployment, settings.EmbeddingModelId);
    }
}

/// <summary>Picks the chat provider configured for chat.</summary>
public sealed class ProviderChatModelFactory(IChatModelFactory azure, IChatModelFactory compatible) : IChatModelFactory
{
    public ProviderChatModelFactory(HttpClient? transport = null)
        : this(new AzureOpenAIChatModelFactory(transport), new OpenAICompatibleChatModelFactory(transport))
    {
    }

    public IChatModel Create(EffectiveModelSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return settings.ChatProvider == ModelProviderKind.OpenAICompatible ? compatible.Create(settings) : azure.Create(settings);
    }
}

/// <summary>Picks the embedding provider configured for embeddings.</summary>
public sealed class ProviderEmbedderFactory(IEmbedderFactory azure, IEmbedderFactory compatible) : IEmbedderFactory
{
    public ProviderEmbedderFactory(HttpClient? transport = null)
        : this(new AzureOpenAIEmbedderFactory(transport), new OpenAICompatibleEmbedderFactory(transport))
    {
    }

    public IEmbedder Create(EffectiveModelSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return settings.EmbeddingProvider == ModelProviderKind.OpenAICompatible ? compatible.Create(settings) : azure.Create(settings);
    }
}
