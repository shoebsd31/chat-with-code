using ChatWithCode.Core.Abstractions;
using ChatWithCode.Core.Domain;
using ChatWithCode.Core.Options;
using ChatWithCode.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace ChatWithCode.Data.Settings;

/// <summary>Merges a project's override over the organization defaults and decrypts secrets.</summary>
public sealed class ModelSettingsResolver(
    ChatWithCodeDbContext db,
    ISecretProtector secrets,
    IOptions<AzureDevOpsOptions> ado) : IModelSettingsResolver
{
    public async Task<EffectiveModelSettings> ResolveAsync(Guid adoProjectId, CancellationToken cancellationToken)
    {
        var organization = ado.Value.Organization;
        var rows = await db.ModelSettings
            .AsNoTracking()
            .Join(db.Organizations.Where(o => o.Name == organization), s => s.OrganizationId, o => o.Id, (s, _) => s)
            .Where(s => s.ProjectId == null || s.ProjectId == adoProjectId)
            .ToListAsync(cancellationToken);

        var org = rows.FirstOrDefault(r => r.ProjectId is null);
        var project = rows.FirstOrDefault(r => r.ProjectId == adoProjectId);
        return Merge(org, project, secrets);
    }

    /// <summary>Project value if set, else organization value. Validates that required values are present.</summary>
    public static EffectiveModelSettings Merge(ModelSettings? org, ModelSettings? project, ISecretProtector secrets)
    {
        ArgumentNullException.ThrowIfNull(secrets);
        T? Pick<T>(Func<ModelSettings, T?> value) where T : class => (project is null ? null : value(project)) ?? (org is null ? null : value(org));
        T? PickValue<T>(Func<ModelSettings, T?> value) where T : struct => (project is null ? null : value(project)) ?? (org is null ? null : value(org));

        var missing = new List<string>();
        var chatProvider = PickValue(s => s.ChatProvider) ?? ModelProviderKind.AzureOpenAI;
        var embeddingProvider = PickValue(s => s.EmbeddingProvider) ?? ModelProviderKind.AzureOpenAI;
        var chatDeployment = Pick(s => s.ChatDeployment);
        var endpoint = Pick(s => s.AzureOpenAIEndpoint);
        var embeddingDeployment = Pick(s => s.EmbeddingDeployment);
        var useManagedIdentity = PickValue(s => s.UseManagedIdentity) ?? false;
        var protectedKey = Pick(s => s.ApiKeyProtected);
        var vectorStore = PickValue(s => s.VectorStore) ?? VectorStoreKind.PgVector;
        var searchEndpoint = Pick(s => s.AzureSearchEndpoint);
        var searchIndex = Pick(s => s.AzureSearchIndexName);
        var protectedSearchKey = Pick(s => s.AzureSearchApiKeyProtected);

        // Azure OpenAI is needed when embeddings use it, or chat uses it and a chat model is set.
        var usesAzure = embeddingProvider == ModelProviderKind.AzureOpenAI ||
            (chatProvider == ModelProviderKind.AzureOpenAI && !string.IsNullOrWhiteSpace(chatDeployment));
        Uri? endpointUri = null;
        if (usesAzure)
        {
            if (!Uri.TryCreate(endpoint, UriKind.Absolute, out endpointUri))
            {
                missing.Add("Azure OpenAI endpoint");
            }

            if (!useManagedIdentity && protectedKey is null)
            {
                missing.Add("Azure OpenAI API key (or turn on managed identity)");
            }
        }
        else if (Uri.TryCreate(endpoint, UriKind.Absolute, out var unused))
        {
            endpointUri = unused;
        }

        if (string.IsNullOrWhiteSpace(embeddingDeployment))
        {
            missing.Add(embeddingProvider == ModelProviderKind.AzureOpenAI ? "embedding deployment" : "embedding model");
        }

        Uri? embeddingBaseUrl = null;
        if (embeddingProvider == ModelProviderKind.OpenAICompatible && !TryHttpUrl(Pick(s => s.EmbeddingBaseUrl), out embeddingBaseUrl))
        {
            missing.Add("embedding server address (OpenAI-compatible)");
        }

        Uri? chatBaseUrl = null;
        if (chatProvider == ModelProviderKind.OpenAICompatible && !string.IsNullOrWhiteSpace(chatDeployment) &&
            !TryHttpUrl(Pick(s => s.ChatBaseUrl), out chatBaseUrl))
        {
            missing.Add("chat server address (OpenAI-compatible)");
        }

        Uri? searchUri = null;
        if (vectorStore == VectorStoreKind.AzureAISearch)
        {
            if (!Uri.TryCreate(searchEndpoint, UriKind.Absolute, out searchUri))
            {
                missing.Add("Azure AI Search endpoint");
            }

            if (string.IsNullOrWhiteSpace(searchIndex))
            {
                missing.Add("Azure AI Search index name");
            }

            if (!useManagedIdentity && protectedSearchKey is null)
            {
                missing.Add("Azure AI Search API key (or turn on managed identity)");
            }
        }

        if (missing.Count > 0)
        {
            throw SettingsIncompleteException.For(missing);
        }

        string? Decrypt(string? value) => value is null ? null : secrets.Unprotect(value);
        return new EffectiveModelSettings
        {
            ChatProvider = chatProvider,
            EmbeddingProvider = embeddingProvider,
            AzureOpenAIEndpoint = endpointUri,
            ChatDeployment = chatDeployment,
            EmbeddingDeployment = embeddingDeployment!,
            EmbeddingDimensions = PickValue(s => s.EmbeddingDimensions) ?? 1536,
            UseManagedIdentity = useManagedIdentity,
            ApiKey = Decrypt(protectedKey),
            ChatBaseUrl = chatBaseUrl,
            ChatApiKey = chatProvider == ModelProviderKind.OpenAICompatible ? Decrypt(Pick(s => s.ChatApiKeyProtected)) : null,
            EmbeddingBaseUrl = embeddingBaseUrl,
            EmbeddingApiKey = embeddingProvider == ModelProviderKind.OpenAICompatible ? Decrypt(Pick(s => s.EmbeddingApiKeyProtected)) : null,
            EmbeddingMaxInputTokens = PickValue(s => s.EmbeddingMaxInputTokens),
            VectorStore = vectorStore,
            AzureSearchEndpoint = searchUri,
            AzureSearchIndexName = searchIndex,
            AzureSearchApiKey = Decrypt(protectedSearchKey),
        };
    }

    /// <summary>An absolute http(s) address. Plain http is allowed: vLLM often runs next to the backend in the same network.</summary>
    public static bool TryHttpUrl(string? value, out Uri? uri)
    {
        uri = null;
        if (!Uri.TryCreate(value?.Trim(), UriKind.Absolute, out var parsed) || (parsed.Scheme != Uri.UriSchemeHttp && parsed.Scheme != Uri.UriSchemeHttps))
        {
            return false;
        }

        uri = parsed;
        return true;
    }
}
