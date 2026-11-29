using System.Net;
using System.Text;
using System.Text.Json;
using ChatWithCode.AzureOpenAI;
using ChatWithCode.Core.Abstractions;
using ChatWithCode.Core.Domain;
using ChatWithCode.Tests.Infrastructure;
using ChatWithCode.Worker.Indexing;

namespace ChatWithCode.Tests.Adapters;

/// <summary>The OpenAI-compatible provider against a fake vLLM-style server (http://vllm:8000/v1).</summary>
public sealed class OpenAICompatibleTests
{
    private static EffectiveModelSettings Settings(string embeddingModel = "Qwen/Qwen3-Embedding-0.6B", string? key = null) => new()
    {
        ChatProvider = ModelProviderKind.OpenAICompatible,
        EmbeddingProvider = ModelProviderKind.OpenAICompatible,
        ChatBaseUrl = new Uri("http://vllm-chat:8000/v1"),
        ChatApiKey = key,
        ChatDeployment = "Qwen/Qwen2.5-Coder-7B-Instruct",
        EmbeddingBaseUrl = new Uri("http://vllm-embed:8000/v1"),
        EmbeddingApiKey = key,
        EmbeddingDeployment = embeddingModel,
        EmbeddingDimensions = 1536,
        VectorStore = VectorStoreKind.PgVector,
    };

    [Fact]
    public async Task Chat_streams_from_the_server_with_its_key_and_token_counts()
    {
        var stub = new StubHttpHandler().On(r => r.RequestUri!.ToString() == "http://vllm-chat:8000/v1/chat/completions", _ => Sse(
            """{"id":"1","object":"chat.completion.chunk","created":1,"model":"m","choices":[{"index":0,"delta":{"role":"assistant","content":"Order"}}]}""",
            """{"id":"1","object":"chat.completion.chunk","created":1,"model":"m","choices":[{"index":0,"delta":{"content":"Service [1]"},"finish_reason":"stop"}]}""",
            """{"id":"1","object":"chat.completion.chunk","created":1,"model":"m","choices":[],"usage":{"prompt_tokens":90,"completion_tokens":12,"total_tokens":102}}"""));

        var model = new ProviderChatModelFactory(new HttpClient(stub)).Create(Settings(key: "vllm-secret"));
        var deltas = new List<ChatDelta>();
        await foreach (var d in model.StreamAsync(new ChatRequest("system", [new ChatMessage(MessageRole.User, "q")], MaxOutputTokens: 800), CancellationToken.None))
        {
            deltas.Add(d);
        }

        Assert.Equal("OrderService [1]", string.Concat(deltas.Select(d => d.Text)));
        Assert.Equal((90, 12), (deltas[^1].PromptTokens, deltas[^1].CompletionTokens));
        var (request, body) = stub.Requests.Single();
        Assert.Equal("Bearer vllm-secret", request.Headers.Authorization!.ToString());
        using var json = JsonDocument.Parse(body!);
        Assert.Equal("Qwen/Qwen2.5-Coder-7B-Instruct", json.RootElement.GetProperty("model").GetString());
        Assert.True(json.RootElement.GetProperty("stream").GetBoolean());
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound, """{"error":{"message":"The model `x` does not exist."}}""", "--served-model-name")]
    [InlineData(HttpStatusCode.Unauthorized, """{"error":{"message":"Unauthorized"}}""", "refused the API key")]
    [InlineData(HttpStatusCode.BadRequest, """{"error":{"message":"This model's maximum context length is 32768 tokens."}}""", "--max-model-len")]
    public async Task Chat_errors_say_what_to_fix(HttpStatusCode status, string body, string hint)
    {
        var stub = new StubHttpHandler().On("/v1/chat/completions", status, body);
        var model = new ProviderChatModelFactory(new HttpClient(stub)).Create(Settings());

        var error = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
        {
            await foreach (var unused in model.StreamAsync(new ChatRequest("s", [new ChatMessage(MessageRole.User, "q")]), CancellationToken.None))
            {
            }
        });

        Assert.Contains(hint, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Smaller_embeddings_are_padded_to_the_index_size()
    {
        var stub = new StubHttpHandler().On("/v1/embeddings", HttpStatusCode.OK, Embeddings(2, 1024));
        var embedder = new ProviderEmbedderFactory(new HttpClient(stub)).Create(Settings("test/pad-1024"));

        var vectors = await embedder.EmbedAsync(["a", "b"], CancellationToken.None);

        Assert.All(vectors, v => Assert.Equal(1536, v.Length));
        Assert.Equal(0.5f, vectors[0][1023]);
        Assert.Equal(0f, vectors[0][1024]); // padding
        Assert.Equal(1024, ((IEmbedderDetails)embedder).NativeDimensions);
        Assert.DoesNotContain("dimensions", stub.Requests.Single().Body, StringComparison.Ordinal);
        Assert.Null(stub.Requests.Single().Request.Headers.Authorization); // no key configured: none sent
        Assert.Contains("\"encoding_format\":\"float\"", stub.Requests.Single().Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Bigger_embeddings_are_asked_for_in_the_index_size()
    {
        var stub = new StubHttpHandler();
        stub.On(r => r.RequestUri!.AbsolutePath == "/v1/embeddings", _ =>
            Json(stub.Requests[^1].Body!.Contains("\"dimensions\":1536", StringComparison.Ordinal) ? Embeddings(1, 1536) : Embeddings(1, 4096)));
        var embedder = new ProviderEmbedderFactory(new HttpClient(stub)).Create(Settings("test/matryoshka-4096"));

        var first = await embedder.EmbedAsync(["a"], CancellationToken.None);
        var second = await embedder.EmbedAsync(["b"], CancellationToken.None);

        Assert.Equal(1536, first[0].Length);
        Assert.Equal(1536, second[0].Length);
        Assert.Equal(3, stub.Requests.Count); // learned on the first call: the second goes straight to the shorter size
        Assert.Contains("\"dimensions\":1536", stub.Requests[^1].Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Bigger_embeddings_that_cannot_be_shortened_are_refused_clearly()
    {
        var stub = new StubHttpHandler();
        stub.On(r => r.RequestUri!.AbsolutePath == "/v1/embeddings", _ =>
            stub.Requests[^1].Body!.Contains("dimensions", StringComparison.Ordinal)
                ? new HttpResponseMessage(HttpStatusCode.BadRequest) { Content = new StringContent("""{"error":{"message":"Model does not support matryoshka representation"}}""", Encoding.UTF8, "application/json") }
                : Json(Embeddings(1, 4096)));
        var embedder = new ProviderEmbedderFactory(new HttpClient(stub)).Create(Settings("test/plain-4096"));

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => embedder.EmbedAsync(["a"], CancellationToken.None));

        Assert.Contains("4096-dimension vectors, more than the 1536", error.Message, StringComparison.Ordinal);
        Assert.Contains("Matryoshka", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Embedding_requests_send_the_key_and_retry_when_the_server_is_busy()
    {
        var calls = 0;
        var stub = new StubHttpHandler().On(r => r.RequestUri!.ToString() == "http://vllm-embed:8000/v1/embeddings", _ =>
            ++calls == 1 ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable) : Json(Embeddings(1, 768)));
        var embedder = new ProviderEmbedderFactory(new HttpClient(stub)).Create(Settings("test/retry-768", key: "embed-key"));

        var vectors = await embedder.EmbedAsync(["a"], CancellationToken.None);

        Assert.Equal(1536, vectors[0].Length);
        Assert.Equal(2, stub.Requests.Count);
        Assert.Equal("Bearer embed-key", stub.Requests[^1].Request.Headers.Authorization!.ToString());
    }

    [Fact]
    public async Task A_server_that_answers_with_something_else_is_explained()
    {
        var stub = new StubHttpHandler().On("/v1/embeddings", HttpStatusCode.OK, """{"object":"list","data":[{"index":0,"embedding":"AAAA"}]}""");
        var embedder = new ProviderEmbedderFactory(new HttpClient(stub)).Create(Settings("test/garbage"));

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => embedder.EmbedAsync(["a"], CancellationToken.None));

        Assert.Contains("isn't OpenAI-style embeddings", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Each_role_uses_its_own_provider()
    {
        var mixed = Settings() with { ChatProvider = ModelProviderKind.AzureOpenAI, AzureOpenAIEndpoint = new Uri("https://contoso.openai.azure.com/"), ApiKey = "k" };

        Assert.IsType<AzureOpenAIChatModel>(new ProviderChatModelFactory().Create(mixed));
        Assert.IsType<OpenAICompatibleEmbedder>(new ProviderEmbedderFactory().Create(mixed));
        Assert.IsType<OpenAICompatibleChatModel>(new ProviderChatModelFactory().Create(Settings()));
    }

    [Theory]
    [InlineData(null, 1500, 8000)]
    [InlineData(8192, 1500, 6963)]
    [InlineData(512, 294, 435)]
    [InlineData(128, 64, 108)]
    public void Chunks_fit_the_embedding_models_input(int? maxInput, int chunkTokens, int embeddingTokens) =>
        Assert.Equal((chunkTokens, embeddingTokens), RepositoryIndexer.Limits(maxInput));

    [Fact]
    public void The_index_identity_follows_the_server_model_and_input_limit()
    {
        Assert.Equal("openai-compatible:vllm-embed:8000/v1/Qwen/Qwen3-Embedding-0.6B", Settings().EmbeddingModelId);
        Assert.Equal("openai-compatible:vllm-embed:8000/v1/Qwen/Qwen3-Embedding-0.6B@8192", (Settings() with { EmbeddingMaxInputTokens = 8192 }).EmbeddingModelId);

        // Unchanged for Azure OpenAI, so upgrading doesn't re-index.
        var azure = Settings() with { EmbeddingProvider = ModelProviderKind.AzureOpenAI, AzureOpenAIEndpoint = new Uri("https://contoso.openai.azure.com/"), EmbeddingDeployment = "text-embedding-3-small" };
        Assert.Equal("azure-openai:contoso.openai.azure.com/text-embedding-3-small", azure.EmbeddingModelId);
    }

    private static string Embeddings(int count, int dimensions)
    {
        var vector = string.Join(',', Enumerable.Range(0, dimensions).Select(_ => "0.5"));
        var data = string.Join(',', Enumerable.Range(0, count).Select(i => $$"""{"object":"embedding","index":{{i}},"embedding":[{{vector}}]}"""));
        return $$$"""{"object":"list","data":[{{{data}}}],"model":"m","usage":{"prompt_tokens":3,"total_tokens":3}}""";
    }

    private static HttpResponseMessage Json(string body) => new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private static HttpResponseMessage Sse(params string[] chunks)
    {
        var body = string.Concat(chunks.Select(c => $"data: {c}\n\n")) + "data: [DONE]\n\n";
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "text/event-stream") };
    }
}
