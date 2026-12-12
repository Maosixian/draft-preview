import { execFileSync } from 'node:child_process';
import { resolveCodex } from './codex-runtime.mjs';
import { availableModel } from './professional/context.mjs';
import { vectorCount, retrieveKnowledge } from './professional/knowledge.mjs';
import { selectWorkRules } from './professional/profile.mjs';
import { methods } from './professional/presets.mjs';
import { rewriteForWindows } from './windows-hotkey/command.mjs';

try {
  execFileSync(resolveCodex(),['login','status'],{windowsHide:true,stdio:'pipe',timeout:30000});
} catch {
  console.error('Open Codex Desktop and sign in on this PC, then run setup again.');
  process.exit(1);
}
// Verify the model/list capability without starting a billable generation.
const version=execFileSync(resolveCodex(),['--version'],{encoding:'utf8',timeout:15000,windowsHide:true}).trim();
const requested=process.env.DRAFT_PREVIEW_MODEL?.trim();
const info=await availableModel(requested);
if(!info)throw new Error('No suitable model in the Codex catalog. Check access and the installed CLI version.');
console.log('Codex CLI',version,'and model catalog available. This does not test online generation.');
const count = await vectorCount();
const found = await retrieveKnowledge('如何说明软件出现错误的复现步骤和预期结果？');
if (!count || !found.length || !(await selectWorkRules('verify')).length || typeof rewriteForWindows !== 'function')
  throw new Error('Knowledge or profile verification failed');
console.log('Codex login OK. Knowledge entries:', count, 'Matches:', found.length, 'Directions:', Object.keys(methods).length);
