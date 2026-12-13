import {createHash} from 'node:crypto';
import {existsSync,readFileSync} from 'node:fs';

const base=existsSync(new URL('../skill/.release.json',import.meta.url))?'../skill/':'../';
const receipt=JSON.parse(readFileSync(new URL(base+(base==='../'?'knowledge-release.json':'.release.json'),import.meta.url),'utf8'));
const path='references/methods.json';
const bytes=readFileSync(new URL(base+path,import.meta.url));
const digest=value=>createHash('sha256').update(value).digest('hex');
if(receipt.name!=='draft-preview'||receipt.files?.[path]!==digest(bytes))throw new Error('Method catalog verification failed.');
const plain=text=>text.normalize('NFKC').toLowerCase().replace(/[^\p{L}\p{N}]+/gu,'');
const sensitive=/(?:password|token|api[_ -]?key|secret|密码|密钥)\s*[:=：]\s*\S+|-----BEGIN [^\n]*PRIVATE KEY-----|\b(?:github_pat_|gh[pousr]_|sk-(?:proj-)?)[a-z0-9_-]{12,}/iu;
const stop=/^(?:ok|好的?|收到|明白了|谢谢|多谢|你好|嗯+|是的?|知道了|再见|\d+)$/u;
const follow=/前文|前面|之前|刚才|继续|这[个里些一]|上[一面次]|照着|同样|类似|接着|沿用|that one|same as before|continue/iu;
const reset=/换个话题|新问题|不参考前文|另一个项目|new topic|unrelated/iu;

export const cards=JSON.parse(bytes).map(([domain,title,patterns,action,check])=>{
  const signals=Array.from(new Set([...patterns.split(','),title.split(' ')[0],title.slice(title.indexOf(' ')+1)]));
  return {id:'m'+digest(title).slice(0,12),domain,title,signals,action,check};
});
const rules=cards.map(c=>c.signals.map(s=>s.split('&').map(plain)));
export function eligible(text) {
  return typeof text==='string' && text.length<=50000 && !sensitive.test(text)
    && !/^\s*(?:\/\w|<environment_context>|# AGENTS\.md|只改写原稿，返回 rewritten|你在用户的改写台中|你是一位草稿编辑)/iu.test(text)
    && plain(text).length>=2 && !stop.test(plain(text));
}
export function contextual(text) {return follow.test(text)&&!reset.test(text);}
function score(groups,normalized,original) {
  let best=0,hits=0;
  for(const pieces of groups) {
    const matches=pieces.every(word=>word && normalized.includes(word) &&
      (!/^[a-z]{1,5}$/.test(word)||new RegExp('\\b'+word+'\\b','i').test(original)));
    if(!matches)continue;
    hits++;
    best=Math.max(best,6+1.6*Math.min(12,pieces.join('').length)+3*(pieces.length-1));
  }
  return best+Math.min(3,Math.max(0,hits-1));
}
export function match(prompt,history=[],{scores,limit=4}={}) {
  if(!eligible(prompt))return [];
  const query=plain(prompt), allowPrior=contextual(prompt);
  const recent=allowPrior?history.slice(-4).reverse().map(x=>typeof x==='string'?{role:'user',text:x}:x)
    .filter(x=>x&&['user','assistant'].includes(x.role)&&eligible(x.text))
    .map(x=>{const text=x.text.length>850?x.text.slice(0,450)+' '+x.text.slice(-400):x.text;return {text,normalized:plain(text),weight:x.role==='user'?1:.65};}):[];
  const ranks=cards.map((card,i)=>{
    const direct=score(rules[i],query,prompt);
    const related=recent.reduce((max,row,index)=>Math.max(max,
      score(rules[i],row.normalized,row.text)*row.weight*(1-index*.2)),0);
    const vector=Math.max(-2,Math.min(2,((scores?.get(card.id)??0.84)-.84)*20));
    return {...card,direct,related,source:direct?'draft':'context',
      score:direct ? direct+Math.min(3,related*.18)+vector : Math.min(11,related*.52)};
  });
  const best=Math.max(0,...ranks.map(r=>r.direct));
  const counts=new Map(),chosen=[];
  for(const row of ranks.sort((a,b)=>b.score-a.score)) {
    if(!row.direct && (!allowPrior || row.related<6 || best>=14))continue;
    if(row.direct && best>=16 && row.score<best*.46)continue;
    const count=counts.get(row.domain)??0;
    if(count>=2 || (!row.direct && chosen.filter(x=>!x.direct).length>=2))continue;
    counts.set(row.domain,count+1);
    chosen.push(row);
    if(chosen.length>=limit)break;
  }
  return chosen;
}
export function render(selected) {
  if(!selected.length)return '';
  return ['以下仅供当前任务参考。遵循用户的目标、最新纠正与授权范围。优先使用合适的具体方法，不必罗列术语。不要把建议当成已经完成的工作。',
    ...selected.map(m=>'• '+m.title+'。'+m.action+'。检查时'+m.check+'。')].join('\n');
}
