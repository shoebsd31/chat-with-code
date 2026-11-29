namespace ChatWithCode.Api.Admin;

/// <summary>Whether a secret is stored, and its last characters so admins can recognize it. Never the value.</summary>
public sealed record SecretState(bool IsSet, string? Hint);

/// <summary>
/// Stored settings at one level. On a project, a null value means "use the organization default".
/// </summary>
public sealed record ModelSettingsDto(
    string? AzureOpenAIEndpoint,
    string? ChatDeployment,
    string? EmbeddingDeployment,
    int? EmbeddingDimensions,
    bool? UseManagedIdentity,
    SecretState ApiKey,
    string? VectorStore,
    string? AzureSearchEndpoint,
    string? AzureSearchIndexName,
    SecretState AzureSearchApiKey,
    DateTimeOffset? UpdatedAt,
    string? UpdatedBy,
    string? ChatProvider = null,
    string? EmbeddingProvider = null,
    string? ChatBaseUrl = null,
    SecretState? ChatApiKey = null,
    string? EmbeddingBaseUrl = null,
    SecretState? EmbeddingApiKey = null,
    int? EmbeddingMaxInputTokens = null);

/// <param name="Organization">Organization defaults.</param>
/// <param name="Project">The project's overrides, when a project was asked for.</param>
/// <param name="CanEdit">Whether the signed-in user is a Chat with code admin.</param>
/// <param name="Problem">Why the effective settings can't be used yet (missing values), or null when complete.</param>
/// <param name="ProvidersConfirmed">An admin has confirmed the chat and embedding providers since they became separate settings.</param>
public sealed record SettingsResponse(ModelSettingsDto Organization, ModelSettingsDto? Project, bool CanEdit, string? Problem, bool ProvidersConfirmed = true);

/// <summary>
/// New values for one level. Text fields: the value, or null/empty to clear (on a project: to inherit).
/// Secrets: null keeps the stored value, "" removes it, anything else replaces it.
/// </summary>
public sealed record SaveSettingsRequest(
    string? AzureOpenAIEndpoint,
    string? ChatDeployment,
    string? EmbeddingDeployment,
    int? EmbeddingDimensions,
    bool? UseManagedIdentity,
    string? ApiKey,
    string? VectorStore,
    string? AzureSearchEndpoint,
    string? AzureSearchIndexName,
    string? AzureSearchApiKey,
    string? ChatProvider = null,
    string? EmbeddingProvider = null,
    string? ChatBaseUrl = null,
    string? ChatApiKey = null,
    string? EmbeddingBaseUrl = null,
    string? EmbeddingApiKey = null,
    int? EmbeddingMaxInputTokens = null);

/// <param name="ReindexQueued">Branches queued for a full re-index because the embedding settings changed.</param>
public sealed record SaveSettingsResponse(SettingsResponse Settings, int ReindexQueued);

public sealed record TestSettingsRequest(Guid? ProjectId);

public sealed record CheckResult(bool Ok, string Message);

public sealed record TestSettingsResponse(CheckResult Embedding, CheckResult Chat);

public sealed record AdminBranchDto(
    string Name,
    bool IsDefault,
    string Status,
    int ProgressDone,
    int ProgressTotal,
    int FileCount,
    int ChunkCount,
    DateTimeOffset? LastIndexedAt,
    string? LastError);

/// <param name="Indexed">Whether any branch of the repository is in the index.</param>
/// <param name="LastPushNotificationAt">When Azure DevOps last sent a push notification for it (null: never).</param>
public sealed record AdminRepositoryDto(Guid Id, string Name, string? DefaultBranch, bool Indexed, IReadOnlyList<AdminBranchDto> Branches, DateTimeOffset? LastPushNotificationAt);

/// <summary>How the service learns about new commits, for the setup instructions on the settings page.</summary>
/// <param name="WebhookConfigured">WEBHOOK_USERNAME and WEBHOOK_PASSWORD are set.</param>
/// <param name="WebhookPath">Path of the endpoint, relative to the service address.</param>
/// <param name="PollIntervalMinutes">0 means "once at startup".</param>
public sealed record PushSetupDto(bool WebhookConfigured, string? WebhookUsername, string WebhookPath, bool PollingEnabled, int PollIntervalMinutes);

/// <summary>The branches to keep indexed. An empty list removes the repository from the index.</summary>
public sealed record SetBranchesRequest(IReadOnlyList<string> Branches);

public sealed record ReindexRequest(string Branch, bool Full);
