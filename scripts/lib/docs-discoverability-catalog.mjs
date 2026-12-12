/**
 * Canonical capability-family discoverability catalog (Phase 7X–Z).
 * Paths are the public narrative pages. Markers must occur in one of those files.
 *
 * Each family maps to path globs (not line numbers). A path matches when the file
 * exists and contains the family slug OR any listed marker (case-insensitive).
 */

/** @typedef {'PUBLIC_CORE' | 'PUBLIC_ADVANCED' | 'EXPERIMENTAL' | 'OPERATOR' | 'DO_NOT_DOCUMENT_AS_FEATURE'} ExposureClass */

/**
 * @typedef {Object} FamilyDiscovery
 * @property {string} slug
 * @property {ExposureClass} exposureClass
 * @property {string[]} llmsMarkers - must appear in llms.txt (slug is always required)
 * @property {{ globs: string[], markers?: string[] }} task - TASK or QUICKSTART path
 * @property {{ globs: string[], markers?: string[] }} [quickstart]
 * @property {{ globs: string[], markers?: string[] }} reference - REFERENCE or CAPABILITY
 * @property {{ globs: string[], markers?: string[] }} [handbook]
 * @property {{ globs: string[], markers?: string[] }} [llmsDoc] - secondary llms-adjacent doc paths
 */

/** @type {FamilyDiscovery[]} */
export const DISCOVERABILITY_FAMILIES = [
  // ── PUBLIC_CORE (13) ──────────────────────────────────────────────────────
  {
    slug: "acquisition-routing",
    exposureClass: "PUBLIC_CORE",
    llmsMarkers: ["acquisition-routing", "http_then_browser"],
    task: { globs: ["docs/choosing-a-tool.md", "docs/tools-reference.md"], markers: ["occam_transcode", "backend_policy"] },
    reference: { globs: ["docs/concepts.md", "docs/concepts.md"], markers: ["ladder", "http_then_browser", "acquisition"] },
  },
  {
    slug: "http-acquisition",
    exposureClass: "PUBLIC_CORE",
    llmsMarkers: ["http-acquisition"],
    task: { globs: ["docs/choosing-a-tool.md", "docs/tools-reference.md"], markers: ["occam_transcode"] },
    reference: { globs: ["docs/concepts.md", "docs/tools-reference.md"], markers: ["HTTP", "http"] },
  },
  {
    slug: "browser-acquisition",
    exposureClass: "PUBLIC_CORE",
    llmsMarkers: ["browser-acquisition"],
    task: { globs: ["docs/choosing-a-tool.md"], markers: ["browser", "occam_transcode"] },
    reference: { globs: ["docs/concepts.md", "docs/concepts.md"], markers: ["browser", "Playwright"] },
  },
  {
    slug: "token-budget",
    exposureClass: "PUBLIC_CORE",
    llmsMarkers: ["token-budget"],
    task: { globs: ["docs/choosing-a-tool.md", "docs/tools-reference.md"], markers: ["max_tokens", "fit_markdown", "focus_query"] },
    reference: { globs: ["docs/tools-reference.md", "docs/tools-reference.md"], markers: ["token", "budget", "max_tokens"] },
  },
  {
    slug: "focus-selection",
    exposureClass: "PUBLIC_CORE",
    llmsMarkers: ["focus-selection"],
    task: { globs: ["docs/choosing-a-tool.md", "docs/tools-reference.md"], markers: ["focus_query", "fit_markdown"] },
    reference: { globs: ["docs/tools-reference.md", "docs/tools-reference.md"], markers: ["focus_query", "fit_markdown", "fragment"] },
  },
  {
    slug: "quality-failure-semantics",
    exposureClass: "PUBLIC_CORE",
    llmsMarkers: ["quality-failure-semantics", "ok:false"],
    task: { globs: ["docs/quick-start.md", "docs/choosing-a-tool.md"], markers: ["ok: false", "ok:false", "failure.code"] },
    reference: { globs: ["docs/failure-codes.md", "docs/failure-codes.md"], markers: ["thin_extract", "ok: false", "unknown"] },
  },
  {
    slug: "probe-diagnostics",
    exposureClass: "PUBLIC_CORE",
    llmsMarkers: ["probe-diagnostics"],
    task: { globs: ["docs/choosing-a-tool.md", "docs/choosing-a-tool.md"], markers: ["occam_probe"] },
    reference: { globs: ["docs/tools-reference.md"], markers: ["occam_probe", "extractability"] },
  },
  {
    slug: "site-mapping",
    exposureClass: "PUBLIC_CORE",
    llmsMarkers: ["site-mapping"],
    task: { globs: ["docs/choosing-a-tool.md", "docs/choosing-a-tool.md"], markers: ["occam_map"] },
    reference: { globs: ["docs/tools-reference.md"], markers: ["occam_map", "sitemap"] },
  },
  {
    slug: "digest-synthesis",
    exposureClass: "PUBLIC_CORE",
    llmsMarkers: ["digest-synthesis"],
    task: { globs: ["docs/choosing-a-tool.md", "docs/playbooks.md"], markers: ["occam_digest"] },
    reference: { globs: ["docs/tools-reference.md"], markers: ["occam_digest"] },
  },
  {
    slug: "runtime-transports",
    exposureClass: "PUBLIC_CORE",
    llmsMarkers: ["runtime-transports"],
    task: { globs: ["docs/quick-start.md"], markers: ["stdio", "MCP"] },
    reference: { globs: ["docs/transports.md", "docs/transports.md"], markers: ["stdio", "transport", "WebSocket"] },
  },
  {
    slug: "mcp-exposure",
    exposureClass: "PUBLIC_CORE",
    llmsMarkers: ["mcp-exposure", "tools/list"],
    task: { globs: ["docs/choosing-a-tool.md", "docs/choosing-a-tool.md"], markers: ["occam_"] },
    reference: { globs: ["docs/tools-reference.md", "MCP_API_SPEC.md", "docs/transports.md"], markers: ["tools/list", "OCCAM_PROFILE"] },
  },
  {
    slug: "client-context",
    exposureClass: "PUBLIC_CORE",
    llmsMarkers: ["client-context"],
    task: { globs: ["docs/choosing-a-tool.md"], markers: ["occam_client_capabilities", "context_tokens"] },
    reference: { globs: ["docs/tools-reference.md", "docs/tools-reference.md"], markers: ["occam_client_capabilities", "OCCAM_CLIENT_CONTEXT_TOKENS"] },
  },
  {
    slug: "install-onboarding",
    exposureClass: "PUBLIC_CORE",
    llmsMarkers: ["install-onboarding"],
    task: { globs: ["docs/quick-start.md", "README.md"], markers: ["install", "doctor", "connect"] },
    quickstart: { globs: ["INSTALL.md", "docs/install.md"], markers: ["install", "doctor"] },
    reference: { globs: ["docs/install.md", "docs/quick-start.md"], markers: ["install", "bootstrap"] },
  },

  // ── PUBLIC_ADVANCED (15) ───────────────────────────────────────────────────
  {
    slug: "network-safety",
    exposureClass: "PUBLIC_ADVANCED",
    llmsMarkers: ["network-safety"],
    task: { globs: ["docs/security.md"], markers: ["private"] },
    reference: { globs: ["docs/security.md", "docs/security.md"], markers: ["SSRF", "private", "network-safety"] },
  },
  {
    slug: "session-fetch",
    exposureClass: "PUBLIC_ADVANCED",
    llmsMarkers: ["session-fetch"],
    task: { globs: ["docs/configuration.md", "docs/choosing-a-tool.md"], markers: ["session_profile"] },
    reference: { globs: ["docs/configuration.md", "docs/configuration.md"], markers: ["session_profile", "OCCAM_SESSIONS_ROOT"] },
  },
  {
    slug: "access-consent",
    exposureClass: "PUBLIC_ADVANCED",
    llmsMarkers: ["access-consent"],
    task: { globs: ["docs/security.md"], markers: ["CAPTCHA"] },
    reference: { globs: ["docs/security.md"], markers: ["CAPTCHA", "private"] },
    handbook: { globs: ["docs/security.md"], markers: ["CAPTCHA"] },
  },
  {
    slug: "structured-materialization",
    exposureClass: "PUBLIC_ADVANCED",
    llmsMarkers: ["structured-materialization"],
    task: { globs: ["docs/tools-reference.md"], markers: ["json_blocks", "json_tables"] },
    reference: { globs: ["docs/tools-reference.md", "docs/tools-reference.md"], markers: ["json_blocks", "json_tables", "structured"] },
  },
  {
    slug: "differential-materialization",
    exposureClass: "PUBLIC_ADVANCED",
    llmsMarkers: ["differential-materialization"],
    task: { globs: ["docs/tools-reference.md"], markers: ["if_none_match", "diff_against"] },
    reference: { globs: ["docs/tools-reference.md", "docs/tools-reference.md"], markers: ["diff_against", "if_none_match"] },
  },
  {
    slug: "web-search",
    exposureClass: "PUBLIC_ADVANCED",
    llmsMarkers: ["web-search"],
    task: { globs: ["docs/choosing-a-tool.md", "docs/choosing-a-tool.md"], markers: ["occam_search"] },
    reference: { globs: ["docs/tools-reference.md", "docs/configuration.md"], markers: ["occam_search", "OCCAM_SEARCH_PROVIDER"] },
  },
  {
    slug: "schema-knowledge-extraction",
    exposureClass: "PUBLIC_ADVANCED",
    llmsMarkers: ["schema-knowledge-extraction"],
    task: { globs: ["docs/choosing-a-tool.md", "docs/choosing-a-tool.md"], markers: ["occam_extract_knowledge"] },
    reference: { globs: ["docs/tools-reference.md"], markers: ["occam_extract_knowledge", "knowledge_schema"] },
  },
  {
    slug: "playbook-resolution",
    exposureClass: "PUBLIC_ADVANCED",
    llmsMarkers: ["playbook-resolution"],
    task: { globs: ["docs/choosing-a-tool.md"], markers: ["occam_playbook_resolve"] },
    reference: { globs: ["docs/tools-reference.md", "docs/playbooks.md"], markers: ["occam_playbook_resolve", "playbook"] },
  },
  {
    slug: "playbook-authoring",
    exposureClass: "PUBLIC_ADVANCED",
    llmsMarkers: ["playbook-authoring"],
    task: { globs: ["docs/choosing-a-tool.md"], markers: ["occam_playbook_save"] },
    reference: { globs: ["docs/tools-reference.md"], markers: ["occam_playbook_save", "sign"] },
  },
  {
    slug: "playbook-healing",
    exposureClass: "PUBLIC_ADVANCED",
    llmsMarkers: ["playbook-healing"],
    task: { globs: ["docs/choosing-a-tool.md"], markers: ["occam_playbook_heal"] },
    reference: { globs: ["docs/tools-reference.md"], markers: ["occam_playbook_heal"] },
  },
  {
    slug: "playbook-validation",
    exposureClass: "PUBLIC_ADVANCED",
    llmsMarkers: ["playbook-validation"],
    task: { globs: ["docs/choosing-a-tool.md"], markers: ["occam_playbook_lint"] },
    reference: { globs: ["docs/tools-reference.md"], markers: ["occam_playbook_lint", "lint"] },
  },
  {
    slug: "receipts",
    exposureClass: "PUBLIC_ADVANCED",
    llmsMarkers: ["receipts"],
    task: { globs: ["docs/receipts.md"], markers: ["receipt"] },
    reference: { globs: ["docs/receipts.md", "docs/receipts.md"], markers: ["Receipt v1", "receipt", "signature"] },
    handbook: { globs: ["docs/concepts.md"], markers: ["receipt", "integrity"] },
  },
  {
    slug: "verification",
    exposureClass: "PUBLIC_ADVANCED",
    llmsMarkers: ["verification"],
    task: { globs: ["docs/receipts.md", "docs/choosing-a-tool.md"], markers: ["occam_verify"] },
    reference: { globs: ["docs/tools-reference.md", "docs/receipts.md"], markers: ["occam_verify", "verify"] },
  },
  {
    slug: "claims-attestation",
    exposureClass: "PUBLIC_ADVANCED",
    llmsMarkers: ["claims-attestation"],
    task: { globs: ["docs/choosing-a-tool.md", "docs/choosing-a-tool.md"], markers: ["occam_claim_check", "occam_attest"] },
    reference: { globs: ["docs/tools-reference.md", "docs/tools-reference.md"], markers: ["occam_claim_check", "occam_attest"] },
    handbook: { globs: ["docs/tools-reference.md"], markers: ["claim_check", "attest"] },
  },
  {
    slug: "dataset-provenance",
    exposureClass: "PUBLIC_ADVANCED",
    llmsMarkers: ["dataset-provenance"],
    task: { globs: ["docs/choosing-a-tool.md"], markers: ["occam_dataset_export"] },
    reference: { globs: ["docs/tools-reference.md"], markers: ["occam_dataset_export", "manifest"] },
  },
];

/** Families that must not appear as positive capability headlines in llms/README feature lists. */
export const DO_NOT_FEATURE_FAMILIES = [
  {
    slug: "canonical-knowledge-ir",
    forbiddenHeadlineMarkers: ["canonical-knowledge-ir", "Canonical IR", "canonical IR codec"],
  },
  {
    slug: "consensus-crosscheck",
    forbiddenHeadlineMarkers: ["consensus proof", "multi-node consensus", "N-of-M consensus"],
  },
];

/** Opt-in env gates that must co-locate with tool names in experimental docs (R2). */
export const OPT_IN_ENV_GATES = [
  { env: "OCCAM_EXAM_MCP", tools: ["occam_exam_submit"], docGlobs: ["docs/receipts.md", "docs/tools-reference.md", "docs/configuration.md"] },
  { env: "OCCAM_BATCH_MCP", tools: ["occam_batch_submit", "occam_batch_status", "occam_batch_results"], docGlobs: ["docs/receipts.md", "docs/tools-reference.md"] },
  { env: "OCCAM_WATCH_MCP", tools: ["occam_watch"], docGlobs: ["docs/receipts.md", "docs/tools-reference.md"] },
  { env: "OCCAM_CONSENSUS_MCP", tools: ["occam_crosscheck"], docGlobs: ["docs/receipts.md", "docs/tools-reference.md"] },
  { env: "OCCAM_ATLAS_MCP", tools: ["occam_failure_atlas"], docGlobs: ["docs/receipts.md", "docs/tools-reference.md"] },
];
