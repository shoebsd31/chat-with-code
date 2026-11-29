import type { Host } from "./host";
import { SseParser } from "./sse";

declare const __BACKEND_URL__: string;

/** Built in when the extension is packaged. */
export const BackendUrl: string = __BACKEND_URL__;

// ---- Backend contracts (mirror ChatWithCode.Api/Chat/ChatContracts.cs) ----

export interface ChatTarget {
  repositoryId: string;
  branch: string;
}

export interface Citation {
  number: number;
  repositoryId: string;
  project: string | null;
  repository: string | null;
  branch: string;
  path: string;
  startLine: number;
  endLine: number;
  symbol: string | null;
  url: string | null;
  used: boolean;
}

export interface Branch {
  name: string;
  isDefault: boolean;
  status: "NotIndexed" | "Queued" | "Indexing" | "Ready" | "Failed";
  lastIndexedAt: string | null;
  fileCount: number;
  progressDone: number;
  progressTotal: number;
  /** Starter questions written from the branch's README (missing until they've been written). */
  suggestedQuestions?: string[] | null;
}

export interface Repository {
  id: string;
  projectId: string;
  project: string;
  name: string;
  branches: Branch[];
}

export interface ConversationSummary {
  id: string;
  title: string;
  updatedAt: string;
  targets: ChatTarget[];
}

export interface Message {
  id: string;
  role: "User" | "Assistant";
  content: string;
  createdAt: string;
  citations: Citation[];
}

export interface Conversation extends Omit<ConversationSummary, "updatedAt"> {
  createdAt: string;
  updatedAt: string;
  messages: Message[];
}

export interface ServiceInfo {
  name: string;
  version: string;
  organization: string;
  extensionConnected: boolean;
}

export interface Me {
  id: string;
  displayName: string;
  isAdmin: boolean;
}

// ---- Admin (mirror ChatWithCode.Api/Admin/AdminContracts.cs) ----

export interface SecretState {
  isSet: boolean;
  hint: string | null;
}

export interface ModelSettings {
  azureOpenAIEndpoint: string | null;
  chatDeployment: string | null;
  embeddingDeployment: string | null;
  embeddingDimensions: number | null;
  useManagedIdentity: boolean | null;
  apiKey: SecretState;
  vectorStore: string | null;
  azureSearchEndpoint: string | null;
  azureSearchIndexName: string | null;
  azureSearchApiKey: SecretState;
  updatedAt: string | null;
  updatedBy: string | null;
  /** "AzureOpenAI" or "OpenAICompatible"; null on a project means "use the organization's". */
  chatProvider: string | null;
  embeddingProvider: string | null;
  chatBaseUrl: string | null;
  chatApiKey: SecretState | null;
  embeddingBaseUrl: string | null;
  embeddingApiKey: SecretState | null;
  embeddingMaxInputTokens: number | null;
}

export interface SettingsResponse {
  organization: ModelSettings;
  project: ModelSettings | null;
  canEdit: boolean;
  problem: string | null;
  /** False on installs upgraded from before chat and embeddings had separate providers, until an admin confirms. */
  providersConfirmed: boolean;
}

/** Secrets: null keeps the stored value, "" removes it, anything else replaces it. */
export interface SaveSettings {
  azureOpenAIEndpoint: string | null;
  chatDeployment: string | null;
  embeddingDeployment: string | null;
  embeddingDimensions: number | null;
  useManagedIdentity: boolean | null;
  apiKey: string | null;
  vectorStore: string | null;
  azureSearchEndpoint: string | null;
  azureSearchIndexName: string | null;
  azureSearchApiKey: string | null;
  chatProvider: string | null;
  embeddingProvider: string | null;
  chatBaseUrl: string | null;
  chatApiKey: string | null;
  embeddingBaseUrl: string | null;
  embeddingApiKey: string | null;
  embeddingMaxInputTokens: number | null;
}

export interface CheckResult {
  ok: boolean;
  message: string;
}

export interface AdminBranch {
  name: string;
  isDefault: boolean;
  status: Branch["status"];
  progressDone: number;
  progressTotal: number;
  fileCount: number;
  chunkCount: number;
  lastIndexedAt: string | null;
  lastError: string | null;
}

export interface AdminRepository {
  id: string;
  name: string;
  defaultBranch: string | null;
  indexed: boolean;
  branches: AdminBranch[];
  lastPushNotificationAt: string | null;
}

export interface PushSetup {
  webhookConfigured: boolean;
  webhookUsername: string | null;
  webhookPath: string;
  pollingEnabled: boolean;
  pollIntervalMinutes: number;
}

/** The signed-in user's usage against their allowance (percentages only). */
export interface MyUsage {
  limited: boolean;
  exempt: boolean;
  monthPercent: number;
  dayPercent: number;
  monthResetsAt: string;
  dayResetsAt: string;
}

export interface ModelPrice {
  model: string;
  inputPerMillion: number;
  outputPerMillion: number;
}

export interface UsageTotals {
  questions: number;
  inputTokens: number;
  outputTokens: number;
  cost: number;
}

export interface UserUsage {
  userId: string;
  userName: string | null;
  questions: number;
  inputTokens: number;
  outputTokens: number;
  cost: number;
  ownAllowance: number | null;
  allowance: number | null;
  percent: number;
}

export interface UsageReport {
  month: string;
  currency: string;
  monthlyAllowance: number | null;
  dailyCapPercent: number;
  prices: ModelPrice[];
  models: string[];
  unpricedModels: string[];
  total: UsageTotals;
  organization: UsageTotals;
  users: UserUsage[];
}

export interface SaveUsageSettings {
  currency: string;
  monthlyAllowance: number | null;
  prices: ModelPrice[];
}

export interface AdminApi {
  settings(projectId?: string): Promise<SettingsResponse>;
  saveSettings(values: SaveSettings, projectId?: string): Promise<{ settings: SettingsResponse; reindexQueued: number }>;
  removeProjectSettings(projectId: string): Promise<void>;
  confirmProviders(): Promise<SettingsResponse>;
  testSettings(projectId?: string): Promise<{ embedding: CheckResult; chat: CheckResult }>;
  repositories(projectId: string): Promise<AdminRepository[]>;
  branches(repositoryId: string): Promise<string[]>;
  setBranches(repositoryId: string, branches: string[]): Promise<AdminRepository>;
  reindex(repositoryId: string, branch: string, full: boolean): Promise<void>;
  pushSetup(): Promise<PushSetup>;
  usage(month?: string): Promise<UsageReport>;
  saveUsageSettings(values: SaveUsageSettings): Promise<UsageReport>;
  setUserAllowance(userId: string, monthlyAllowance: number | null, userName?: string | null): Promise<UsageReport>;
}

export type ChatEvent =
  | { type: "conversation"; conversationId: string; title: string; question: string }
  | { type: "delta"; text: string }
  | { type: "citations"; citations: Citation[]; answerFound: boolean }
  | { type: "done"; messageId: string; promptTokens: number | null; completionTokens: number | null }
  | { type: "error"; message: string };

export interface AskRequest {
  question: string;
  conversationId?: string;
  targets?: ChatTarget[];
}

/** A failed call, with a message written for the person using the page. */
export class ApiError extends Error {
  constructor(
    message: string,
    readonly status: number,
    readonly title = "Something went wrong",
  ) {
    super(message);
  }
}

export type FetchLike = (input: string, init?: RequestInit) => Promise<Response>;

export interface Api {
  baseUrl: string;
  info(): Promise<ServiceInfo>;
  me(): Promise<Me>;
  myUsage(): Promise<MyUsage>;
  repositories(): Promise<Repository[]>;
  conversations(): Promise<ConversationSummary[]>;
  conversation(id: string): Promise<Conversation>;
  deleteConversation(id: string): Promise<void>;
  /** Ask a question; events arrive through onEvent until the stream ends. */
  ask(request: AskRequest, onEvent: (event: ChatEvent) => void, signal?: AbortSignal): Promise<void>;
  admin: AdminApi;
}

export function createApi(host: Host, baseUrl: string = BackendUrl, fetchImpl: FetchLike = (i, init) => fetch(i, init)): Api {
  const root = baseUrl.replace(/\/+$/, "");

  async function headers(anonymous = false): Promise<Record<string, string>> {
    if (anonymous) return { Accept: "application/json" };
    const [appToken, accessToken] = await Promise.all([host.getAppToken(), host.getAccessToken()]);
    return { Accept: "application/json", Authorization: `Bearer ${appToken}`, "X-AzureDevOps-Token": accessToken };
  }

  async function send(path: string, init: RequestInit = {}, anonymous = false): Promise<Response> {
    if (!root) {
      throw new ApiError("This copy of the extension was packaged without a backend address. Ask your admin to package it with --backend-url.", 0, "Not set up");
    }
    let response: Response;
    try {
      response = await fetchImpl(`${root}${path}`, { ...init, headers: { ...(await headers(anonymous)), ...(init.headers ?? {}) } });
    } catch (error) {
      if ((error as Error).name === "AbortError") throw error;
      throw new ApiError(
        `Can't reach the Chat with code service at ${root}. It may be down, or blocked by a network or browser (CORS) setting. If this keeps happening, tell your admin.`,
        0,
        "Can't connect",
      );
    }
    if (!response.ok) throw await toError(response);
    return response;
  }

  const getJson = async <T>(path: string, anonymous = false) => (await send(path, {}, anonymous)).json() as Promise<T>;
  const sendJson = async <T>(method: string, path: string, body?: unknown): Promise<T> => {
    const response = await send(path, { method, headers: { "Content-Type": "application/json" }, body: body === undefined ? undefined : JSON.stringify(body) });
    return (response.status === 204 || response.status === 202 ? undefined : await response.json()) as T;
  };
  const project = (projectId?: string) => (projectId ? `/api/admin/projects/${encodeURIComponent(projectId)}/settings` : "/api/admin/settings");

  return {
    baseUrl: root,
    info: () => getJson<ServiceInfo>("/api/info", true),
    me: () => getJson<Me>("/api/me"),
    myUsage: () => getJson<MyUsage>("/api/me/usage"),
    repositories: () => getJson<Repository[]>("/api/repositories"),
    conversations: () => getJson<ConversationSummary[]>("/api/conversations"),
    conversation: (id) => getJson<Conversation>(`/api/conversations/${encodeURIComponent(id)}`),
    deleteConversation: async (id) => {
      await send(`/api/conversations/${encodeURIComponent(id)}`, { method: "DELETE" });
    },
    admin: {
      settings: (projectId) => getJson<SettingsResponse>(`/api/admin/settings${projectId ? `?projectId=${encodeURIComponent(projectId)}` : ""}`),
      saveSettings: (values, projectId) => sendJson("PUT", project(projectId), values),
      removeProjectSettings: (projectId) => sendJson("DELETE", project(projectId)),
      confirmProviders: () => sendJson("POST", "/api/admin/settings/confirm-providers"),
      testSettings: (projectId) => sendJson("POST", "/api/admin/settings/test", { projectId: projectId ?? null }),
      repositories: (projectId) => getJson<AdminRepository[]>(`/api/admin/projects/${encodeURIComponent(projectId)}/repositories`),
      branches: (repositoryId) => getJson<string[]>(`/api/admin/repositories/${encodeURIComponent(repositoryId)}/branches`),
      setBranches: (repositoryId, branches) => sendJson("PUT", `/api/admin/repositories/${encodeURIComponent(repositoryId)}/branches`, { branches }),
      pushSetup: () => getJson<PushSetup>("/api/admin/push-notifications"),
      reindex: (repositoryId, branch, full) => sendJson("POST", `/api/admin/repositories/${encodeURIComponent(repositoryId)}/reindex`, { branch, full }),
      usage: (month) => getJson<UsageReport>(`/api/admin/usage${month ? `?month=${encodeURIComponent(month)}` : ""}`),
      saveUsageSettings: (values) => sendJson("PUT", "/api/admin/usage/settings", values),
      setUserAllowance: (userId, monthlyAllowance, userName) =>
        sendJson("PUT", `/api/admin/usage/users/${encodeURIComponent(userId)}`, { monthlyAllowance, userName: userName ?? null }),
    },
    ask: async (request, onEvent, signal) => {
      const response = await send("/api/chat", {
        method: "POST",
        headers: { "Content-Type": "application/json", Accept: "text/event-stream" },
        body: JSON.stringify(request),
        signal,
      });
      if (!response.body) throw new ApiError("The service sent an empty answer.", response.status);

      const reader = response.body.pipeThrough(new TextDecoderStream()).getReader();
      const parser = new SseParser();
      for (;;) {
        const { value, done } = await reader.read();
        if (done) break;
        for (const message of parser.feed(value)) {
          onEvent({ type: message.event, ...JSON.parse(message.data) } as ChatEvent);
        }
      }
    },
  };
}

async function toError(response: Response): Promise<ApiError> {
  let detail: string | undefined;
  let title: string | undefined;
  try {
    const problem = (await response.json()) as { detail?: string; title?: string };
    detail = problem.detail;
    title = problem.title;
  } catch {
    // Not a problem+json body.
  }
  const fallback =
    response.status === 401
      ? "You're not signed in to the Chat with code service. Reload the page."
      : response.status >= 500
        ? "The Chat with code service had a problem. Try again in a moment."
        : `The request failed (${response.status}).`;
  return new ApiError(detail ?? fallback, response.status, title);
}
