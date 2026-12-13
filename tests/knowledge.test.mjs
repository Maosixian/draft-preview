import {test} from 'node:test';
import assert from 'node:assert/strict';
import {spawnSync} from 'node:child_process';
import {fileURLToPath} from 'node:url';
import {mkdtempSync, mkdirSync, writeFileSync, rmSync} from 'node:fs';
import {join} from 'node:path';
import {tmpdir} from 'node:os';
import {chooseIntent} from '../windows/professional/intent.mjs';
import {rewriteForWindows} from '../windows/windows-hotkey/command.mjs';

const matcher=()=>import('../windows/professional/expertise.mjs');
const id='11111111-1111-4111-9111-111111111111';
test('colloquial descriptions identify specific actions and validation',async()=>{
  const {match,cards}=await matcher();
  assert.equal(new Set(cards.map(m=>m.id)).size,cards.length);
  for(const card of cards)assert.ok(card.title && card.domain && card.action && card.check && card.signals.length);
  for(const [q,label] of [
    ['标题和正文挤在一起，没有主次','视觉层级'],
    ['整张卡片都能打开详情吗','整卡点击'],
    ['每个条目逐个出现，别同时进场','错时入场'],
    ['输完停一下才请求搜索结果','防抖'],
    ['把讨论结果整理成会议纪要','会议纪要'],
    ['这份表里有重复行，帮我检查','去重'],
    ['服务偶尔超时，如何复现','复现'],
    ['论文结论有出处吗','来源'],
    ['要能只用键盘操作','键盘'],
  ])assert.ok(match(q).some(m=>m.title.includes(label)),q);
  assert.equal(chooseIntent('调整一下段落的间距，重新设计').id,'revise');
  for(const t of ['好','多谢','2+2','继续','好的','你好'])assert.deepEqual(match(t),[]);
});
test('same follow-up can refer to two different tasks; explicit change of subject resets the match',async()=>{
  const {match}=await matcher();
  const q='这一处也按刚才的方法处理';
  assert.ok(match(q,['整理会议纪要']).some(x=>x.title.includes('会议纪要')));
  assert.ok(match(q,['希望只用键盘操作']).some(x=>x.title.includes('键盘')));
  assert.ok(!match('换个话题，这个脚本如何复现报错',['整理会议纪要']).some(x=>x.title.includes('会议纪要')));
});
test('vector ties abstain and never override precise instructions',async()=>{
  const {combineMethods}=await import('../windows/professional/knowledge.mjs');
  const scores=[{id:'a',score:.96},{id:'b',score:.957}];
  assert.deepEqual(combineMethods('一条无关的消息',[],scores),[]);
  assert.match(combineMethods('整理会议纪要',[],scores)[0].section,/会议纪要/);
});
test('a preview exposes only catalog names, never raw labels from the chat',async()=>{
  const {match}=await matcher();
  const draft='总结会议纪要',label=match(draft)[0].title;
  const out=await rewriteForWindows({draft,link:'codex://threads/'+id},async()=>({
    rewritten:'请整理本次会议记录。',checks:[],evidence:{chatState:'bound',retrievedKnowledge:[{section:label},{section:'ignored arbitrary text'}]}
  }));
  assert.deepEqual(out.references,[label]);
  assert.doesNotMatch(out.text,/ignored/);
});
test('optional hook emits reviewed methods only, fails quietly, never copies inputs',()=>{
  const file=fileURLToPath(new URL('../windows/professional/chat.mjs',import.meta.url));
  const call=(input)=>spawnSync(process.execPath,[file],{input,encoding:'utf8',timeout:5000});
  const payload={hook_event_name:'UserPromptSubmit',prompt:'请帮我整理会议纪要 SAMPLE_DATA_SHOULD_STAY_LOCAL'};
  const a=call(JSON.stringify(payload));
  assert.equal(a.status,0);assert.doesNotMatch(a.stdout,/SAMPLE_DATA/);
  assert.match(JSON.parse(a.stdout).hookSpecificOutput.additionalContext,/会议纪要/);
  for(const input of ['{',JSON.stringify({...payload,hook_event_name:'Stop'}),JSON.stringify({...payload,prompt:['password','test-only'].join('=')+payload.prompt})]){
    const r=call(input);assert.equal(r.status,0);assert.equal(r.stdout.trim(),'');
  }
});
test('only opted-in history from this chat is eligible; discard tools and commentary',async()=>{
  const {recent}=await import('../windows/professional/chat.mjs');
  const root=mkdtempSync(join(tmpdir(),'draft-context-'));
  try{
    mkdirSync(join(root,'sessions'));
    const log=join(root,'sessions','rollout-example-'+id+'.jsonl');
    const events=[{type:'session_meta',payload:{id}},
      {type:'response_item',payload:{type:'message',role:'user',content:[{type:'input_text',text:'整理会议纪要'}]}},
      {type:'event_msg',payload:{type:'agent_message',phase:'commentary',message:'skip'}},
      {type:'response_item',payload:{type:'function_call_output',output:'skip'}}];
    writeFileSync(log,events.map(x=>JSON.stringify(x)).join('\n'));
    const event={session_id:id,transcript_path:log,prompt:'接着做'};
    assert.deepEqual(recent(event,root),[{role:'user',text:'整理会议纪要'}]);
    assert.deepEqual(recent({...event,session_id:id.replace('1','2')},root),[]);
    const other=join(root,'rollout-example-'+id+'.jsonl');
    writeFileSync(other,events.map(x=>JSON.stringify(x)).join('\n'));
    assert.deepEqual(recent({...event,transcript_path:other},root),[]);
  }finally{rmSync(root,{recursive:true,force:true});}
});
