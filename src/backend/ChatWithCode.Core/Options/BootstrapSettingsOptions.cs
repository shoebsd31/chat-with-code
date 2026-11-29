using ChatWithCode.Core.Domain;

namespace ChatWithCode.Core.Options;

/// <summary>
/// Optional starting values for the organization defaults, read from configuration
/// (the "AzureOpenAI" and "VectorStore" sections). They are saved once, when no organization
/// settings exist yet; after that, settings are managed in Azure DevOps and these are ignored.
/// </summary>
public sealed class AzureOpenAIBootstrapOptions
{
    public const string SectionName = "AzureOpenAI";

    public string? Endpoint { get; set; }
    public string? ApiKey { get; set; }
    public bool UseManagedIdentity { get; set; }
    public string? ChatDeployment { get; set; }
    public string? EmbeddingDeployment { get; set; }
    public int EmbeddingDimensions { get; set; } = 1536;
}

public sealed class VectorStoreBootstrapOptions
{
    public const string SectionName = "VectorStore";

    public VectorStoreKind Kind { get; set; } = VectorStoreKind.PgVector;
    public string? AzureSearchEndpoint { get; set; }
    public string? AzureSearchIndexName { get; set; }
    public string? AzureSearchApiKey { get; set; }
}

/// <summary>
/// Optional starting values for OpenAI-compatible servers such as vLLM (the "OpenAICompatible" section).
/// Chat uses the server when ChatBaseUrl is set, embeddings when EmbeddingBaseUrl is set; otherwise
/// that role uses Azure OpenAI. Saved once, like <see cref="AzureOpenAIBootstrapOptions"/>.
/// </summary>
public sealed class OpenAICompatibleBootstrapOptions
{
    public const string SectionName = "OpenAICompatible";

    public string? ChatBaseUrl { get; set; }
    public string? ChatApiKey { get; set; }
    public string? ChatModel { get; set; }
    public string? EmbeddingBaseUrl { get; set; }
    public string? EmbeddingApiKey { get; set; }
    public string? EmbeddingModel { get; set; }
    public int? EmbeddingMaxInputTokens { get; set; }
}
