import { readdirSync, statSync } from 'node:fs';
import { basename, dirname, isAbsolute, join, resolve } from 'node:path';

function isExecutableFile(path) {
  return statSync(path, {throwIfNoEntry:false})?.isFile() === true;
}

export function resolveCodex(env=process.env, platform=process.platform) {
  const pinned = env.DRAFT_PREVIEW_CODEX;
  if (pinned && (!isAbsolute(pinned) || isExecutableFile(pinned))) return pinned;
  if (platform !== 'win32' || !env.LOCALAPPDATA) {
    if (pinned) throw new Error('The configured Codex executable is missing.');
    return platform === 'win32' ? 'codex.exe' : 'codex';
  }

  const base = resolve(env.LOCALAPPDATA, 'OpenAI', 'Codex', 'bin');
  // The desktop installer replaces its build directory during an upgrade.
  if (pinned && (dirname(dirname(pinned)).toLowerCase() !== base.toLowerCase() ||
    basename(pinned).toLowerCase() !== 'codex.exe' || !/^[a-f0-9]{16}$/i.test(basename(dirname(pinned))))) {
    throw new Error('The configured Codex executable is missing.');
  }
  if (!statSync(base,{throwIfNoEntry:false})?.isDirectory()) {
    if (pinned) throw new Error('The configured desktop runtime is unavailable.');
    return 'codex.exe';
  }
  const installed = readdirSync(base,{withFileTypes:true})
    .filter(entry => entry.isDirectory() && /^[0-9a-f]{16}$/i.test(entry.name))
    .map(entry => join(base,entry.name,'codex.exe'))
    .filter(isExecutableFile);
  if (installed.length === 1) return installed[0];
  const search = (env.Path ?? env.PATH ?? '').split(';').filter(isAbsolute);
  for (const directory of search) {
    const candidate = resolve(directory,'codex.exe').toLowerCase();
    const match = installed.find(file=>file.toLowerCase()===candidate);
    if (match) return match;
  }
  if (installed.length > 1) throw new Error('Multiple desktop runtimes found. Codex PATH is ambiguous.');
  if (pinned) throw new Error('The configured desktop runtime is unavailable.');
  return 'codex.exe';
}
