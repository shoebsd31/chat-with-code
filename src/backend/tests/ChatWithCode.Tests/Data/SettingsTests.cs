using ChatWithCode.Core.Abstractions;
using ChatWithCode.Core.Domain;
using ChatWithCode.Core.Options;
using ChatWithCode.Data;
using ChatWithCode.Data.Entities;
using ChatWithCode.Data.Settings;
using ChatWithCode.Tests.Infrastructure;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace ChatWithCode.Tests.Data;

public sealed class SettingsMergeTests
{
    private static readonly PlainSecretProtector Secrets = new();

    [Fact]
    public void Project_values_override_organization_defaults()
    {
        var org = Row(endpoint: "https://org.openai.azure.com/", embed: "embed-org", key: "enc:org-key", chat: "chat-org");
        var project = new ModelSettings { Scope = SettingScope.Project, ProjectId = Guid.NewGuid(), ChatDeployment = "chat-project", ApiKeyProtected = "enc:project-key" };

        var merged = ModelSettingsResolver.Merge(org, project, Secrets);

        Assert.Equal(new Uri("https://org.openai.azure.com/"), merged.AzureOpenAIEndpoint); // inherited
        Assert.Equal("embed-org", merged.EmbeddingDeployment);                               // inherited
        Assert.Equal("chat-project", merged.ChatDeployment);                                 // overridden
        Assert.Equal("project-key", merged.ApiKey);                                          // overridden and decrypted
        Assert.Equal(1536, merged.EmbeddingDimensions);
        Assert.Equal(VectorStoreKind.PgVector, merged.VectorStore);
    }

    [Fact]
    public void Missing_values_are_listed()
    {
        var error = Assert.Throws<SettingsIncompleteException>(() => ModelSettingsResolver.Merge(null, null, Secrets));

        Assert.Contains("Azure OpenAI endpoint", error.Message, StringComparison.Ordinal);
        Assert.Contains("embedding deployment", error.Message, StringComparison.Ordinal);
        Assert.Contains("API key", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_fully_self_hosted_setup_needs_no_Azure_OpenAI()
    {
        var org = new ModelSettings
        {
            Scope = SettingScope.Organization,
            ChatProvider = ModelProviderKind.OpenAICompatible,
            EmbeddingProvider = ModelProviderKind.OpenAICompatible,
            ChatBaseUrl = "http://vllm-chat:8000/v1",
            ChatDeployment = "qwen-coder",
            EmbeddingBaseUrl = "http://vllm-embed:8000/v1",
            EmbeddingApiKeyProtected = "enc:embed-key",
            EmbeddingDeployment = "qwen-embed",
            EmbeddingMaxInputTokens = 8192,
        };

        var merged = ModelSettingsResolver.Merge(org, null, Secrets);

        Assert.Null(merged.AzureOpenAIEndpoint);
        Assert.Equal(new Uri("http://vllm-embed:8000/v1"), merged.EmbeddingBaseUrl);
        Assert.Equal("embed-key", merged.EmbeddingApiKey);
        Assert.Null(merged.ChatApiKey);
        Assert.Equal(8192, merged.EmbeddingMaxInputTokens);
    }

    [Fact]
    public void Each_role_asks_only_for_what_its_provider_needs()
    {
        // vLLM chat without an address; Azure embeddings without an endpoint.
        var org = new ModelSettings { Scope = SettingScope.Organization, ChatProvider = ModelProviderKind.OpenAICompatible, ChatDeployment = "qwen", EmbeddingDeployment = "embed" };

        var error = Assert.Throws<SettingsIncompleteException>(() => ModelSettingsResolver.Merge(org, null, Secrets));

        Assert.Contains("chat server address (OpenAI-compatible)", error.Message, StringComparison.Ordinal);
        Assert.Contains("Azure OpenAI endpoint", error.Message, StringComparison.Ordinal); // embeddings still use Azure
    }

    [Fact]
    public void A_project_can_switch_only_its_chat_to_a_self_hosted_model()
    {
        var org = Row(endpoint: "https://org.openai.azure.com/", embed: "text-embedding-3-small", key: "enc:org-key", chat: "gpt-6-luna");
        var project = new ModelSettings { Scope = SettingScope.Project, ProjectId = Guid.NewGuid(), ChatProvider = ModelProviderKind.OpenAICompatible, ChatBaseUrl = "http://vllm:8000/v1", ChatDeployment = "llama" };

        var merged = ModelSettingsResolver.Merge(org, project, Secrets);

        Assert.Equal((ModelProviderKind.OpenAICompatible, ModelProviderKind.AzureOpenAI), (merged.ChatProvider, merged.EmbeddingProvider));
        Assert.Equal("llama", merged.ChatDeployment);
        Assert.Equal("text-embedding-3-small", merged.EmbeddingDeployment);
    }

    [Fact]
    public void Managed_identity_needs_no_key()
    {
        var org = Row(endpoint: "https://org.openai.azure.com/", embed: "embed", key: null);
        org.UseManagedIdentity = true;

        var merged = ModelSettingsResolver.Merge(org, null, Secrets);

        Assert.True(merged.UseManagedIdentity);
        Assert.Null(merged.ApiKey);
    }

    [Fact]
    public void Azure_AI_Search_requires_its_own_settings()
    {
        var org = Row(endpoint: "https://org.openai.azure.com/", embed: "embed", key: "enc:k");
        org.VectorStore = VectorStoreKind.AzureAISearch;

        var error = Assert.Throws<SettingsIncompleteException>(() => ModelSettingsResolver.Merge(org, null, Secrets));
        Assert.Contains("Azure AI Search endpoint", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Settings_text_never_contains_keys()
    {
        var merged = ModelSettingsResolver.Merge(Row("https://org.openai.azure.com/", "embed", "enc:super-secret"), null, Secrets);
        Assert.DoesNotContain("super-secret", merged.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Data_protection_round_trips_and_explains_a_lost_key_ring()
    {
        var protector = new DataProtectionSecretProtector(new EphemeralDataProtectionProvider());
        var stored = protector.Protect("my-key");

        Assert.NotEqual("my-key", stored);
        Assert.Equal("my-key", protector.Unprotect(stored));

        var otherKeyRing = new DataProtectionSecretProtector(new EphemeralDataProtectionProvider());
        var error = Assert.Throws<InvalidOperationException>(() => otherKeyRing.Unprotect(stored));
        Assert.Contains("key ring", error.Message, StringComparison.Ordinal);
    }

    private static ModelSettings Row(string endpoint, string embed, string? key, string? chat = null) => new()
    {
        Scope = SettingScope.Organization,
        AzureOpenAIEndpoint = endpoint,
        EmbeddingDeployment = embed,
        ApiKeyProtected = key,
        ChatDeployment = chat,
    };
}

[Collection(PostgresCollection.Name)]
public sealed class SettingsBootstrapTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Configuration_seeds_organization_defaults_once()
    {
        await using var t = await postgres.CreateMigratedDbAsync();
        await new DatabaseInitializer(t.Context, t.Clock, NullLogger<DatabaseInitializer>.Instance).InitializeAsync("contoso");

        var config = new AzureOpenAIBootstrapOptions
        {
            Endpoint = "https://contoso.openai.azure.com/",
            ApiKey = "from-env",
            EmbeddingDeployment = "text-embedding-3-small",
            ChatDeployment = "gpt-6-luna",
        };
        Assert.True(await Bootstrapper(t, config).ApplyAsync());

        // A second start with different values doesn't overwrite what's saved.
        config.EmbeddingDeployment = "changed";
        Assert.False(await Bootstrapper(t, config).ApplyAsync());

        var row = await t.NewContext().ModelSettings.SingleAsync();
        Assert.Equal("text-embedding-3-small", row.EmbeddingDeployment);
        Assert.Equal("enc:from-env", row.ApiKeyProtected);
        Assert.Equal(SettingScope.Organization, row.Scope);
        Assert.Equal("configuration", row.UpdatedBy);
    }

    [Fact]
    public async Task Nothing_is_saved_without_an_endpoint()
    {
        await using var t = await postgres.CreateMigratedDbAsync();
        await new DatabaseInitializer(t.Context, t.Clock, NullLogger<DatabaseInitializer>.Instance).InitializeAsync("contoso");

        Assert.False(await Bootstrapper(t, new AzureOpenAIBootstrapOptions()).ApplyAsync());
        Assert.False(await t.NewContext().ModelSettings.AnyAsync());
    }

    [Fact]
    public async Task Configuration_can_point_both_roles_at_vllm()
    {
        await using var t = await postgres.CreateMigratedDbAsync();
        await new DatabaseInitializer(t.Context, t.Clock, NullLogger<DatabaseInitializer>.Instance).InitializeAsync("contoso");

        var compatible = new OpenAICompatibleBootstrapOptions
        {
            ChatBaseUrl = "http://vllm-chat:8000/v1", ChatModel = "Qwen/Qwen2.5-Coder-7B-Instruct", ChatApiKey = "secret",
            EmbeddingBaseUrl = "http://vllm-embed:8000/v1", EmbeddingModel = "Qwen/Qwen3-Embedding-0.6B", EmbeddingMaxInputTokens = 8192,
        };
        Assert.True(await Bootstrapper(t, new AzureOpenAIBootstrapOptions(), compatible).ApplyAsync());

        var row = await t.NewContext().ModelSettings.SingleAsync();
        Assert.Equal((ModelProviderKind.OpenAICompatible, ModelProviderKind.OpenAICompatible), (row.ChatProvider, row.EmbeddingProvider));
        Assert.Equal(("Qwen/Qwen2.5-Coder-7B-Instruct", "Qwen/Qwen3-Embedding-0.6B"), (row.ChatDeployment, row.EmbeddingDeployment));
        Assert.Equal("enc:secret", row.ChatApiKeyProtected);
        Assert.Equal(8192, row.EmbeddingMaxInputTokens);
        Assert.True(row.ProvidersConfirmed);
        _ = ModelSettingsResolver.Merge(row, null, new PlainSecretProtector()); // complete without Azure OpenAI
    }

    private static ModelSettingsBootstrapper Bootstrapper(TestDb t, AzureOpenAIBootstrapOptions config, OpenAICompatibleBootstrapOptions? compatible = null) => new(
        t.NewContext(),
        new PlainSecretProtector(),
        t.Clock,
        Options.Create(new AzureDevOpsOptions { Organization = "contoso" }),
        Options.Create(config),
        Options.Create(new VectorStoreBootstrapOptions()),
        NullLogger<ModelSettingsBootstrapper>.Instance,
        Options.Create(compatible ?? new OpenAICompatibleBootstrapOptions()));
}
