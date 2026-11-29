import { describe, expect, it } from "vitest";
import type { ModelSettings } from "../common/api";
import { effectiveProvider, toForm, toRequest } from "./ModelSettingsCard";

const unset = { isSet: false, hint: null };
const settings = (overrides: Partial<ModelSettings>): ModelSettings => ({
  azureOpenAIEndpoint: null, chatDeployment: null, embeddingDeployment: null, embeddingDimensions: null, useManagedIdentity: null,
  apiKey: unset, vectorStore: null, azureSearchEndpoint: null, azureSearchIndexName: null, azureSearchApiKey: unset, updatedAt: null, updatedBy: null,
  chatProvider: null, embeddingProvider: null, chatBaseUrl: null, chatApiKey: unset, embeddingBaseUrl: null, embeddingApiKey: unset, embeddingMaxInputTokens: null,
  ...overrides,
});

describe("provider settings form", () => {
  it("defaults the organization to Azure OpenAI and projects to the organization's choice", () => {
    expect(toForm(settings({}), false)).toMatchObject({ chatProvider: "AzureOpenAI", embeddingProvider: "AzureOpenAI" });
    expect(toForm(settings({}), true)).toMatchObject({ chatProvider: "", embeddingProvider: "" });
    expect(effectiveProvider("", "OpenAICompatible")).toBe("OpenAICompatible");
    expect(effectiveProvider("", null)).toBe("AzureOpenAI");
    expect(effectiveProvider("AzureOpenAI", "OpenAICompatible")).toBe("AzureOpenAI");
  });

  it("sends vLLM servers, keys and the input limit", () => {
    const form = {
      ...toForm(settings({ chatProvider: "OpenAICompatible", embeddingProvider: "OpenAICompatible", chatApiKey: { isSet: true, hint: "…1234" } }), false),
      chatBaseUrl: " http://vllm-chat:8000/v1 ",
      chat: "Qwen/Qwen2.5-Coder-7B-Instruct",
      embeddingBaseUrl: "http://vllm-embed:8000/v1",
      embedding: "Qwen/Qwen3-Embedding-0.6B",
      embeddingKey: "new-key",
      maxInput: "8192",
      removeChatKey: true,
    };

    expect(toRequest(form)).toMatchObject({
      chatProvider: "OpenAICompatible",
      embeddingProvider: "OpenAICompatible",
      chatBaseUrl: "http://vllm-chat:8000/v1",
      chatDeployment: "Qwen/Qwen2.5-Coder-7B-Instruct",
      chatApiKey: "", // remove
      embeddingApiKey: "new-key",
      embeddingMaxInputTokens: 8192,
    });
  });

  it("keeps saved keys when nothing is typed, and a project inherits empty fields", () => {
    const request = toRequest(toForm(settings({ chatApiKey: { isSet: true, hint: "…1234" } }), true));
    expect(request.chatApiKey).toBeNull();
    expect(request.chatProvider).toBeNull();
    expect(request.embeddingMaxInputTokens).toBeNull();
  });
});
