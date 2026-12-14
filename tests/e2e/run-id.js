// One id per Playwright run, so two runs at the same time never share sign-in files or output folders.
// The runner evaluates the config first and its workers inherit the environment, so every process sees the same id.
// Set E2E_RUN_ID yourself to reuse a folder on purpose.
process.env.E2E_RUN_ID ??= `${new Date().toISOString().replace(/[:.]/g, '-')}-${process.pid}`;

export const RUN_ID = process.env.E2E_RUN_ID;
export const AUTH_DIR = `.auth/${RUN_ID}`;
