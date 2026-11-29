import { useEffect, useState } from "react";
import { ApiError, type Api, type CheckResult, type ModelSettings, type SaveSettings, type SecretState, type SettingsResponse } from "../common/api";
import { Icon } from "../common/Icon";

type AuthChoice = "key" | "identity" | "inherit";

/** "" on a project means "use the organization's provider". */
export type ProviderChoice = "" | "AzureOpenAI" | "OpenAICompatible";

interface Form {
  chatProvider: ProviderChoice;
  embeddingProvider: ProviderChoice;
  endpoint: string;
  chat: string;
  embedding: string;
  dimensions: string;
  auth: AuthChoice;
  apiKey: string;
  removeKey: boolean;
  chatBaseUrl: string;
  chatKey: string;
  removeChatKey: boolean;
  embeddingBaseUrl: string;
  embeddingKey: string;
  removeEmbeddingKey: boolean;
  maxInput: string;
  vectorStore: string;
  searchEndpoint: string;
  searchIndex: string;
  searchKey: string;
  removeSearchKey: boolean;
}

const provider = (value: string | null | undefined, isProject: boolean): ProviderChoice =>
  value === "OpenAICompatible" || value === "AzureOpenAI" ? value : isProject ? "" : "AzureOpenAI";

export function toForm(s: ModelSettings | null, isProject: boolean): Form {
  return {
    chatProvider: provider(s?.chatProvider, isProject),
    embeddingProvider: provider(s?.embeddingProvider, isProject),
    endpoint: s?.azureOpenAIEndpoint ?? "",
    chat: s?.chatDeployment ?? "",
    embedding: s?.embeddingDeployment ?? "",
    dimensions: s?.embeddingDimensions?.toString() ?? "",
    auth: s?.useManagedIdentity == null ? (isProject ? "inherit" : "key") : s.useManagedIdentity ? "identity" : "key",
    apiKey: "",
    removeKey: false,
    chatBaseUrl: s?.chatBaseUrl ?? "",
    chatKey: "",
    removeChatKey: false,
    embeddingBaseUrl: s?.embeddingBaseUrl ?? "",
    embeddingKey: "",
    removeEmbeddingKey: false,
    maxInput: s?.embeddingMaxInputTokens?.toString() ?? "",
    vectorStore: s?.vectorStore ?? (isProject ? "" : "PgVector"),
    searchEndpoint: s?.azureSearchEndpoint ?? "",
    searchIndex: s?.azureSearchIndexName ?? "",
    searchKey: "",
    removeSearchKey: false,
  };
}

export function toRequest(f: Form): SaveSettings {
  const text = (v: string) => (v.trim() === "" ? null : v.trim());
  const secret = (value: string, remove: boolean) => (remove ? "" : value.trim() === "" ? null : value.trim());
  const number = (v: string) => (v.trim() === "" ? null : Number(v));
  return {
    chatProvider: text(f.chatProvider),
    embeddingProvider: text(f.embeddingProvider),
    azureOpenAIEndpoint: text(f.endpoint),
    chatDeployment: text(f.chat),
    embeddingDeployment: text(f.embedding),
    embeddingDimensions: number(f.dimensions),
    useManagedIdentity: f.auth === "inherit" ? null : f.auth === "identity",
    apiKey: secret(f.apiKey, f.removeKey),
    chatBaseUrl: text(f.chatBaseUrl),
    chatApiKey: secret(f.chatKey, f.removeChatKey),
    embeddingBaseUrl: text(f.embeddingBaseUrl),
    embeddingApiKey: secret(f.embeddingKey, f.removeEmbeddingKey),
    embeddingMaxInputTokens: number(f.maxInput),
    vectorStore: text(f.vectorStore),
    azureSearchEndpoint: text(f.searchEndpoint),
    azureSearchIndexName: text(f.searchIndex),
    azureSearchApiKey: secret(f.searchKey, f.removeSearchKey),
  };
}

/** The provider a role really uses: the project's choice, else the organization's, else Azure OpenAI. */
export function effectiveProvider(choice: ProviderChoice, org: string | null | undefined): Exclude<ProviderChoice, ""> {
  return choice || (org === "OpenAICompatible" ? "OpenAICompatible" : "AzureOpenAI");
}

/**
 * Which models answer questions and index code, and where the index is kept. Chat and embeddings each use
 * Azure OpenAI or an OpenAI-compatible server (vLLM, OpenAI, Ollama, …). On the organization page these are
 * the defaults; on a project page, empty fields use the organization value (shown as the placeholder).
 */
export function ModelSettingsCard({ api, projectId, projectName }: { api: Api; projectId?: string; projectName?: string }) {
  const isProject = projectId !== undefined;
  const [data, setData] = useState<SettingsResponse>();
  const [form, setForm] = useState<Form>();
  const [loadError, setLoadError] = useState<string>();
  const [saving, setSaving] = useState(false);
  const [message, setMessage] = useState<{ tone: "ok" | "error"; text: string }>();
  const [testing, setTesting] = useState(false);
  const [test, setTest] = useState<{ embedding: CheckResult; chat: CheckResult }>();
  const [confirming, setConfirming] = useState(false);

  useEffect(() => {
    api.admin
      .settings(projectId)
      .then((d) => {
        setData(d);
        setForm(toForm(isProject ? d.project : d.organization, isProject));
      })
      .catch((e: Error) => setLoadError(e.message));
  }, [api, projectId, isProject]);

  const title = isProject ? `Models and index for ${projectName ?? "this project"}` : "Models and index";
  if (loadError) {
    return (
      <section className="card">
        <h2>{title}</h2>
        <div className="notice error" role="alert">
          <Icon name="warn" />
          <div className="grow">{loadError}</div>
        </div>
      </section>
    );
  }
  if (!data || !form) {
    return (
      <section className="card" role="status">
        <h2>{title}</h2>
        <p>Loading settings…</p>
      </section>
    );
  }

  const stored = isProject ? data.project! : data.organization;
  const org = data.organization;
  const readOnly = !data.canEdit;
  const set = <K extends keyof Form>(key: K, value: Form[K]) => {
    setForm({ ...form, [key]: value });
    setMessage(undefined);
  };
  const inherited = (value: string | number | null | undefined, fallback: string) => (isProject ? (value ? `Organization: ${value}` : "Organization default not set") : fallback);
  const dirty = JSON.stringify(toRequest(form)) !== JSON.stringify(toRequest(toForm(stored, isProject)));
  const chatProvider = effectiveProvider(form.chatProvider, org.chatProvider);
  const embeddingProvider = effectiveProvider(form.embeddingProvider, org.embeddingProvider);
  const usesAzure = chatProvider === "AzureOpenAI" || embeddingProvider === "AzureOpenAI";
  const before = toForm(stored, isProject);
  const embeddingChanged = (["embeddingProvider", "embedding", "dimensions", "embeddingBaseUrl", "maxInput", "vectorStore"] as const).some((k) => form[k].trim() !== before[k].trim());

  const save = async () => {
    setSaving(true);
    setMessage(undefined);
    try {
      const result = await api.admin.saveSettings(toRequest(form), projectId);
      setData(result.settings);
      setForm(toForm(isProject ? result.settings.project : result.settings.organization, isProject));
      setMessage({
        tone: "ok",
        text: result.reindexQueued > 0 ? `Saved. ${result.reindexQueued} branch(es) will be re-indexed with the new embedding model.` : "Saved.",
      });
    } catch (e) {
      setMessage({ tone: "error", text: e instanceof ApiError ? e.message : String(e) });
    } finally {
      setSaving(false);
    }
  };

  const confirmProviders = async () => {
    setConfirming(true);
    try {
      setData(await api.admin.confirmProviders());
    } catch (e) {
      setMessage({ tone: "error", text: (e as Error).message });
    } finally {
      setConfirming(false);
    }
  };

  const runTest = async () => {
    setTesting(true);
    setTest(undefined);
    try {
      setTest(await api.admin.testSettings(projectId));
    } catch (e) {
      setMessage({ tone: "error", text: (e as Error).message });
    } finally {
      setTesting(false);
    }
  };

  const removeOverride = async () => {
    if (!projectId) return;
    setSaving(true);
    try {
      await api.admin.removeProjectSettings(projectId);
      const fresh = await api.admin.settings(projectId);
      setData(fresh);
      setForm(toForm(fresh.project, true));
      setMessage({ tone: "ok", text: "This project now uses the organization settings." });
    } catch (e) {
      setMessage({ tone: "error", text: (e as Error).message });
    } finally {
      setSaving(false);
    }
  };

  const providerLabel = (p: string | null | undefined) => (p === "OpenAICompatible" ? "OpenAI-compatible server" : "Azure OpenAI");

  return (
    <section className="card" aria-labelledby="models-heading">
      <h2 id="models-heading">{title}</h2>
      <p>{isProject ? "Leave a field empty to use the organization setting." : "Defaults for every project. Projects can override them in Project settings."}</p>

      {!isProject && !data.providersConfirmed && data.canEdit && (
        <div className="notice info confirm-providers" role="status">
          <Icon name="chat" />
          <div className="grow">
            <strong>Chat and indexing can now use different models, including self-hosted ones (vLLM).</strong> This organization uses{" "}
            {providerLabel(org.chatProvider)} for chat and {providerLabel(org.embeddingProvider)} for indexing. Check the settings below, then confirm.
          </div>
          <button type="button" className="btn small" onClick={() => void confirmProviders()} disabled={confirming}>
            {confirming ? "Confirming…" : "Confirm providers"}
          </button>
        </div>
      )}
      {readOnly && (
        <div className="notice warn" style={{ marginBottom: 14 }}>
          <Icon name="warn" />
          <div className="grow">Only Chat with code admins can change these settings. Admins are listed in the service's CHAT_ADMINS setting.</div>
        </div>
      )}
      {data.problem && !isProject && (
        <div className="notice error" style={{ marginBottom: 14 }} role="status">
          <Icon name="warn" />
          <div className="grow">{data.problem}</div>
        </div>
      )}

      <fieldset className="form" disabled={readOnly || saving}>
        {/* ---------------- Chat ---------------- */}
        <div className="subsection">
          <h3>Chat model</h3>
          <ProviderSwitch name="chat-provider" label="Answers questions using" value={form.chatProvider} isProject={isProject} orgValue={org.chatProvider} onChange={(v) => set("chatProvider", v)} />
          {chatProvider === "AzureOpenAI" ? (
            <Field label="Chat deployment" hint="The Azure OpenAI deployment that answers questions, e.g. gpt-6-luna.">
              {(id) => <input id={id} value={form.chat} onChange={(e) => set("chat", e.target.value)} placeholder={inherited(org.chatDeployment, "gpt-6-luna")} />}
            </Field>
          ) : (
            <CompatibleFields
              role="chat"
              baseUrl={form.chatBaseUrl}
              model={form.chat}
              keyValue={form.chatKey}
              removeKey={form.removeChatKey}
              stored={stored.chatApiKey}
              orgKey={org.chatApiKey}
              orgBaseUrl={org.chatBaseUrl}
              orgModel={org.chatDeployment}
              isProject={isProject}
              readOnly={readOnly}
              modelExample="Qwen/Qwen2.5-Coder-7B-Instruct"
              urlExample="http://vllm-chat:8000/v1"
              onBaseUrl={(v) => set("chatBaseUrl", v)}
              onModel={(v) => set("chat", v)}
              onKey={(v) => set("chatKey", v)}
              onRemoveKey={(v) => set("removeChatKey", v)}
            />
          )}
        </div>

        {/* ---------------- Embeddings ---------------- */}
        <div className="subsection">
          <h3>Embedding model</h3>
          <ProviderSwitch name="embedding-provider" label="Indexes code using" value={form.embeddingProvider} isProject={isProject} orgValue={org.embeddingProvider} onChange={(v) => set("embeddingProvider", v)} />
          {embeddingProvider === "AzureOpenAI" ? (
            <Field label="Embedding deployment" hint="The Azure OpenAI deployment that indexes code, e.g. text-embedding-3-small.">
              {(id) => <input id={id} value={form.embedding} onChange={(e) => set("embedding", e.target.value)} placeholder={inherited(org.embeddingDeployment, "text-embedding-3-small")} />}
            </Field>
          ) : (
            <>
              <CompatibleFields
                role="embedding"
                baseUrl={form.embeddingBaseUrl}
                model={form.embedding}
                keyValue={form.embeddingKey}
                removeKey={form.removeEmbeddingKey}
                stored={stored.embeddingApiKey}
                orgKey={org.embeddingApiKey}
                orgBaseUrl={org.embeddingBaseUrl}
                orgModel={org.embeddingDeployment}
                isProject={isProject}
                readOnly={readOnly}
                modelExample="Qwen/Qwen3-Embedding-0.6B"
                urlExample="http://vllm-embed:8000/v1"
                onBaseUrl={(v) => set("embeddingBaseUrl", v)}
                onModel={(v) => set("embedding", v)}
                onKey={(v) => set("embeddingKey", v)}
                onRemoveKey={(v) => set("removeEmbeddingKey", v)}
              />
              <Field
                label="Maximum input (tokens)"
                hint="The model's input limit (vLLM --max-model-len). Code is split into pieces that fit. Leave empty for 8,191, OpenAI's limit."
              >
                {(id) => <input id={id} type="number" min={128} step={1} inputMode="numeric" value={form.maxInput} onChange={(e) => set("maxInput", e.target.value)} placeholder={inherited(org.embeddingMaxInputTokens, "8191")} />}
              </Field>
              <span className="field-hint">Models with up to 1,536-dimension vectors work as they are. Bigger ones need a model that can produce shorter vectors (Matryoshka), such as Qwen3-Embedding.</span>
            </>
          )}
        </div>

        {/* ---------------- Azure OpenAI connection ---------------- */}
        {usesAzure && (
          <div className="subsection">
            <h3>Azure OpenAI connection</h3>
            <Field label="Endpoint" hint="Your Azure OpenAI resource, e.g. https://your-resource.openai.azure.com/">
              {(id) => <input id={id} type="url" value={form.endpoint} onChange={(e) => set("endpoint", e.target.value)} placeholder={inherited(org.azureOpenAIEndpoint, "https://your-resource.openai.azure.com/")} />}
            </Field>

            <div className="field">
              <span className="field-label" id="auth-label">
                Sign-in
              </span>
              <div className="segmented" role="radiogroup" aria-labelledby="auth-label">
                {isProject && <Radio name="auth" value="inherit" current={form.auth} onChange={(v) => set("auth", v)} label="Organization setting" />}
                <Radio name="auth" value="key" current={form.auth} onChange={(v) => set("auth", v)} label="API key" />
                <Radio name="auth" value="identity" current={form.auth} onChange={(v) => set("auth", v)} label="Managed identity" />
              </div>
              {form.auth === "identity" && <span className="field-hint">The service's managed identity needs the Cognitive Services OpenAI User role on the resource.</span>}
            </div>

            {form.auth === "inherit" && <span className="field-hint">Uses the organization's sign-in setting{org.apiKey.isSet ? " and key" : ""}.</span>}
            {form.auth === "key" && (
              <SecretField
                label="API key"
                value={form.apiKey}
                remove={form.removeKey}
                stored={stored.apiKey}
                orgStored={org.apiKey}
                isProject={isProject}
                readOnly={readOnly}
                emptyText="No key saved yet."
                onValue={(v) => set("apiKey", v)}
                onRemove={(v) => set("removeKey", v)}
              />
            )}
          </div>
        )}

        <details className="advanced">
          <summary>Advanced</summary>
          <div className="grid2">
            {embeddingProvider === "AzureOpenAI" && (
              <Field label="Embedding dimensions" hint="PostgreSQL needs 1536; Azure AI Search accepts 256–3072.">
                {(id) => <input id={id} type="number" min={256} max={3072} value={form.dimensions} onChange={(e) => set("dimensions", e.target.value)} placeholder={inherited(org.embeddingDimensions, "1536")} />}
              </Field>
            )}
            <Field label="Vector store" hint="Where the index is kept.">
              {(id) => (
                <select id={id} value={form.vectorStore} onChange={(e) => set("vectorStore", e.target.value)}>
                  {isProject && <option value="">Organization setting</option>}
                  <option value="PgVector">PostgreSQL (pgvector)</option>
                  <option value="AzureAISearch">Azure AI Search</option>
                </select>
              )}
            </Field>
          </div>
        </details>

        {(form.vectorStore === "AzureAISearch" || (form.vectorStore === "" && org.vectorStore === "AzureAISearch")) && (
          <div className="subsection">
            <h3>Azure AI Search</h3>
            <div className="grid2">
              <Field label="Search endpoint" hint="e.g. https://your-search.search.windows.net">
                {(id) => <input id={id} type="url" value={form.searchEndpoint} onChange={(e) => set("searchEndpoint", e.target.value)} placeholder={inherited(org.azureSearchEndpoint, "https://your-search.search.windows.net")} />}
              </Field>
              <Field label="Index name" hint="Created automatically on the first indexing run.">
                {(id) => <input id={id} value={form.searchIndex} onChange={(e) => set("searchIndex", e.target.value)} placeholder={inherited(org.azureSearchIndexName, "chat-with-code")} />}
              </Field>
            </div>
            {form.auth === "identity" || (form.auth === "inherit" && org.useManagedIdentity) ? (
              <span className="field-hint">Uses the managed identity, which needs the Search Index Data Contributor and Search Service Contributor roles.</span>
            ) : (
              <SecretField
                label="Search admin key"
                value={form.searchKey}
                remove={form.removeSearchKey}
                stored={stored.azureSearchApiKey}
                orgStored={org.azureSearchApiKey}
                isProject={isProject}
                readOnly={readOnly}
                emptyText="No key saved."
                placeholder="Paste the admin key"
                onValue={(v) => set("searchKey", v)}
                onRemove={(v) => set("removeSearchKey", v)}
              />
            )}
          </div>
        )}

        {embeddingChanged && (stored.embeddingDeployment || isProject) && (
          <div className="notice warn">
            <Icon name="warn" />
            <div className="grow">Changing the embedding model, its server or input limit, or the vector store re-indexes every affected branch from scratch. Answers may be incomplete until that finishes.</div>
          </div>
        )}
      </fieldset>

      <div className="actions">
        {!readOnly && (
          <button type="button" className="btn primary" onClick={() => void save()} disabled={saving}>
            {saving ? "Saving…" : "Save"}
          </button>
        )}
        {!readOnly && (
          <button type="button" className="btn" onClick={() => void runTest()} disabled={testing || saving || dirty} title={dirty ? "Save your changes first; the test uses the saved settings." : undefined}>
            <Icon name="refresh" /> {testing ? "Testing…" : "Test saved settings"}
          </button>
        )}
        {!readOnly && isProject && (
          <button type="button" className="btn ghost" onClick={() => void removeOverride()} disabled={saving}>
            Use organization settings
          </button>
        )}
        {dirty && !readOnly && <span className="muted small">Unsaved changes</span>}
        {!dirty && stored.updatedAt && (
          <span className="muted small">
            Last changed {new Date(stored.updatedAt).toLocaleString()}
            {stored.updatedBy ? ` by ${stored.updatedBy}` : ""}
          </span>
        )}
      </div>

      {message && (
        <p className={message.tone === "ok" ? "saved" : "notice error"} role={message.tone === "ok" ? "status" : "alert"}>
          {message.text}
        </p>
      )}
      {test && (
        <ul className="checks" aria-live="polite">
          {(["embedding", "chat"] as const).map((k) => (
            <li key={k}>
              <span className={`dot ${test[k].ok ? "ok" : "bad"}`} aria-hidden="true" />
              <div>
                <div>{k === "embedding" ? "Embedding model" : "Chat model"}</div>
                <div className="muted">{test[k].message}</div>
              </div>
            </li>
          ))}
        </ul>
      )}
    </section>
  );
}

function ProviderSwitch({
  name,
  label,
  value,
  isProject,
  orgValue,
  onChange,
}: {
  name: string;
  label: string;
  value: ProviderChoice;
  isProject: boolean;
  orgValue: string | null;
  onChange(value: ProviderChoice): void;
}) {
  const id = `${name}-label`;
  return (
    <div className="field">
      <span className="field-label" id={id}>
        {label}
      </span>
      <div className="segmented" role="radiogroup" aria-labelledby={id}>
        {isProject && <Radio name={name} value="" current={value} onChange={onChange} label={`Organization setting (${orgValue === "OpenAICompatible" ? "OpenAI-compatible" : "Azure OpenAI"})`} />}
        <Radio name={name} value="AzureOpenAI" current={value} onChange={onChange} label="Azure OpenAI" />
        <Radio name={name} value="OpenAICompatible" current={value} onChange={onChange} label="OpenAI-compatible (vLLM, Ollama, OpenAI, …)" />
      </div>
    </div>
  );
}

function CompatibleFields(props: {
  role: "chat" | "embedding";
  baseUrl: string;
  model: string;
  keyValue: string;
  removeKey: boolean;
  stored: SecretState | null;
  orgKey: SecretState | null;
  orgBaseUrl: string | null;
  orgModel: string | null;
  isProject: boolean;
  readOnly: boolean;
  modelExample: string;
  urlExample: string;
  onBaseUrl(v: string): void;
  onModel(v: string): void;
  onKey(v: string): void;
  onRemoveKey(v: boolean): void;
}) {
  const inherited = (value: string | null, fallback: string) => (props.isProject ? (value ? `Organization: ${value}` : "Organization default not set") : fallback);
  return (
    <>
      <div className="grid2">
        <Field label="Server address" hint={`The API root, ending in /v1 for vLLM, e.g. ${props.urlExample}`}>
          {(id) => <input id={id} type="url" value={props.baseUrl} onChange={(e) => props.onBaseUrl(e.target.value)} placeholder={inherited(props.orgBaseUrl, props.urlExample)} />}
        </Field>
        <Field label="Model" hint="The exact name the server serves (vLLM: the model path or --served-model-name).">
          {(id) => <input id={id} value={props.model} onChange={(e) => props.onModel(e.target.value)} placeholder={inherited(props.orgModel, props.modelExample)} />}
        </Field>
      </div>
      <SecretField
        label="API key (optional)"
        value={props.keyValue}
        remove={props.removeKey}
        stored={props.stored}
        orgStored={props.orgKey}
        isProject={props.isProject}
        readOnly={props.readOnly}
        emptyText="No key: fine for a vLLM server started without --api-key."
        placeholder="The server's API key, if it has one"
        onValue={props.onKey}
        onRemove={props.onRemoveKey}
      />
    </>
  );
}

function SecretField({
  label,
  value,
  remove,
  stored,
  orgStored,
  isProject,
  readOnly,
  emptyText,
  placeholder = "Paste the key",
  onValue,
  onRemove,
}: {
  label: string;
  value: string;
  remove: boolean;
  stored: SecretState | null;
  orgStored: SecretState | null;
  isProject: boolean;
  readOnly: boolean;
  emptyText: string;
  placeholder?: string;
  onValue(v: string): void;
  onRemove(v: boolean): void;
}) {
  const isSet = stored?.isSet ?? false;
  const hint = isSet
    ? readOnly
      ? `A key is saved (${stored!.hint}).`
      : `Saved (${stored!.hint}). Leave empty to keep it.`
    : isProject && orgStored?.isSet
      ? "Uses the organization key."
      : emptyText;
  return (
    <Field label={label} hint={hint}>
      {(id) => (
        <div className="row">
          <input id={id} type="password" autoComplete="off" value={value} onChange={(e) => onValue(e.target.value)} placeholder={isSet ? "••••••••••••" : placeholder} disabled={remove} />
          {isSet && (
            <label className="check">
              <input type="checkbox" checked={remove} onChange={(e) => onRemove(e.target.checked)} /> Remove
            </label>
          )}
        </div>
      )}
    </Field>
  );
}

let fieldCounter = 0;

function Field({ label, hint, children }: { label: string; hint?: string; children: (id: string) => React.ReactNode }) {
  const [id] = useState(() => `field-${++fieldCounter}`);
  return (
    <div className="field">
      <label className="field-label" htmlFor={id}>
        {label}
      </label>
      {children(id)}
      {hint && <span className="field-hint">{hint}</span>}
    </div>
  );
}

function Radio<T extends string>({ name, value, current, onChange, label }: { name: string; value: T; current: string; onChange(v: T): void; label: string }) {
  return (
    <label className={`segment${current === value ? " selected" : ""}`}>
      <input type="radio" name={name} value={value} checked={current === value} onChange={() => onChange(value)} />
      {label}
    </label>
  );
}
