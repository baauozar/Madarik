// The run's saved sessions hold live sign-in cookies: delete them when the run ends.
import { rmSync } from 'node:fs';
import { AUTH_DIR } from './run-id.js';

export default async function globalTeardown() {
  rmSync(AUTH_DIR, { recursive: true, force: true });
}
