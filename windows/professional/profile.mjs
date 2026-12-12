import { readFile } from 'node:fs/promises';
let cached;
export function readWorkProfile() {
  cached ??= readFile(new URL('./writing-rules.json', import.meta.url), 'utf8').then(JSON.parse);
  return cached;
}
export async function selectWorkRules(intent) {
  return (await readWorkProfile()).rules.filter(({for:types}) => types.includes('all') || types.includes(intent)).slice(0,8);
}
