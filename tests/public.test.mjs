import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { createHash } from 'node:crypto';
import { methods } from '../windows/professional/presets.mjs';
import { chooseHistory, messagesFromTurns } from '../windows/professional/context.mjs';
import { checkPreservation } from '../windows/professional/intent.mjs';
import { rewriteForWindows } from '../windows/windows-hotkey/command.mjs';

const read = name => readFileSync(new URL('../windows/' + name, import.meta.url), 'utf8');
const link='codex://threads/11111111-1111-4111-9111-111111111111';

test('model selection is local to the user',()=>{
  for (const path of ['windows-hotkey/Engine.cs','windows-hotkey/command.mjs','rewrite.mjs','check.mjs']) {
    assert.doesNotMatch(read(path), /['"]gpt-\d/);
  }
});

test('the public knowledge manifest only refers to files in this package',()=>{
  const m=JSON.parse(read('knowledge-release.json'));
  assert.equal(m.version,'1.1.0');
  assert.equal(Object.keys(m.files).length,4);
  for (const [name,hash] of Object.entries(m.files)) {
    assert.match(name,/^references\/(?:[a-z-]+\.md|methods\.json)$/);
    assert.equal(createHash('sha256').update(read(name)).digest('hex'),hash);
  }
});

test('automatic and manual previews use the selected conversation',async()=>{
  assert.equal(Object.keys(methods).length,25);
  for(const mode of ['auto',...Object.keys(methods)]) {
    const r=await rewriteForWindows({link,draft:'把会议记录整理得简短一些。',mode},async(input,scope)=>{
      assert.equal(scope.authorizedThreadId,link.slice('codex://threads/'.length));
      assert.equal(input.mode,mode);
      return {rewritten:'请精简会议记录。',checks:[],evidence:{chatState:'bound'}};
    });
    assert.equal(r.text,'请精简会议记录。');
  }
});

test('invalid routes and sensitive input are rejected before calling the model',async()=>{
  const never=()=>assert.fail('unexpected generation');
  await assert.rejects(rewriteForWindows({link:link+'?test',draft:'测试'},never),/chat/);
  await assert.rejects(rewriteForWindows({link,draft:['password','test-only'].join('=')},never),/private/);
});

test('preserve explicit limits and recent corrections',()=>{
  assert.ok(checkPreservation('请保留 3 份，先不要发布。','立即发布。').some(x=>x.state==='check'));
  assert.ok(checkPreservation('先别改设置。','改掉设置。').some(x=>x.state==='check'));
  const turns=[{items:[{type:'userMessage',content:[{type:'text',text:'背景资料'.repeat(600)+'先只讨论。'}]}]}];
  assert.ok(chooseHistory('继续刚才的讨论',messagesFromTurns(turns))[0].text.endsWith('先只讨论。'));
});

test('no simulated input or clipboard fallback',()=>{
  for(const path of ['WindowsAccess.cs','WindowEvents.cs','ActiveChat.cs']) {
    assert.doesNotMatch(read('windows-hotkey/'+path),/SendInput|OpenClipboard|SetClipboardData|SendKeys/);
  }
});
