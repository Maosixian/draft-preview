import { resolveCodex } from '../codex-runtime.mjs';
import { spawn } from 'node:child_process';
import { createInterface } from 'node:readline';
import { fileURLToPath } from 'node:url';

const chatIdPattern = /^[0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12}$/i;
const sensitiveText = /-----BEGIN [^\n]*PRIVATE KEY-----|\b(?:github_pat_|gh[pousr]_|sk-(?:proj-)?)[A-Za-z0-9_-]{12,}|(?:password|secret|token|api[_ -]?key|密码|密钥)\s*[=:：]\s*\S+|https?:\/\/\S*[?&](?:token|signature|password|secret|key)=\S*/iu;

export function parseChatLink(link) {
  let url;
  try { url = new URL(link.trim()); }
  catch { throw new Error('请使用 Codex 的本机聊天链接。'); }
  const id = url.pathname.slice(1);
  if (url.protocol !== 'codex:' || url.hostname !== 'threads' || !chatIdPattern.test(id)) {
    throw new Error('请使用 Codex 的本机聊天链接。');
  }
  return id;
}

// A trailing sentence often contains the final correction or scope of permission.
export function excerpt(text,limit) {
  if(text.length<=limit)return text;
  const front=Math.floor(limit*0.53);
  let head=text.slice(0,front);
  let tail=text.slice(-(limit-front-3));
  if(/[\uD800-\uDBFF]$/.test(head))head=head.slice(0,-1);
  if(/^[\uDC00-\uDFFF]/.test(tail))tail=tail.slice(1);
  return head+'\n…\n'+tail;
}

export function messagesFromTurns(turns) {
  return turns.flatMap((turn, index) => {
    const input = [];
    for (const [itemIndex, item] of (turn.items ?? []).entries()) {
      const user = item.type === 'userMessage';
      const assistant = item.type === 'agentMessage' && item.phase !== 'commentary';
      if (!user && !assistant) continue;
      const joined = user
        ? (item.content ?? []).filter(({type}) => type === 'text').map(({text}) => text).join('\n')
        : (item.text ?? '');
      const text = joined.split('\n').filter((line) => !sensitiveText.test(line)).join('\n').trim();
      if (!text) continue;
      input.push({ id:'c' + index + '-' + itemIndex, role:user ? 'user' : 'assistant', text:excerpt(text,1400) });
    }
    return input;
  });
}

function terms(value) {
  const normalized = value.toLowerCase().normalize('NFKC');
  const result = new Set(normalized.match(/[a-z0-9]{2,}/g) ?? []);
  for (const word of normalized.match(/\p{Script=Han}{2,}/gu) ?? []) {
    for (let i = 0; i + 1 < word.length; i++) result.add(word.slice(i, i + 2));
  }
  return result;
}

export function chooseHistory(draft, messages) {
  const query = terms(draft);
  const isFollowup = /(?:刚才|刚刚|前面|之前|上次|上述|这段|这个|这里|这次|这条|那份|我们的|还有|继续|同样|上一版|再检查|刚定|按上面|照着|沿用)/u.test(draft);
  const latestUser=messages.findLastIndex(message=>message.role==='user');
  const ranked = messages.map((message, i) => {
    const overlap = [...terms(message.text)].filter((word) => query.has(word)).length;
    const recent = i >= messages.length - 6;
    const score = overlap * 4 + (message.role === 'user' ? 1 : 0) + (recent ? 2 : 0);
    return { message, score, i, match: overlap >= 1 || (isFollowup && recent) };
  }).filter(({match}) => match);
  const priority = entry => isFollowup && (entry.i===latestUser || entry.i===messages.length-1) ? 1 : 0;
  return ranked.sort((a,b) => priority(b)-priority(a) || b.score-a.score || b.i-a.i)
    .slice(0,7).sort((a,b)=>a.i-b.i).map(({message})=>message);
}

async function withReader(signal,operation) {
  const runtime = resolveCodex();
  const childSignal = AbortSignal.any([AbortSignal.timeout(13_000), ...(signal ? [signal] : [])]);
  const app = spawn(runtime, ['app-server','--stdio','--disable','apps','--disable','plugins'], {
    windowsHide:true, stdio:['pipe','pipe','ignore'], signal:childSignal,
    cwd:fileURLToPath(new URL('../worker/',import.meta.url)),
  });
  const reader = createInterface({ input: app.stdout });
  const pending = new Map();
  let closedError;
  let id = 0;
  function fail(error) {
    closedError=error;
    for (const { reject } of pending.values()) reject(error);
    pending.clear();
  }
  reader.on('line', (line) => {
    let reply;
    try { reply = JSON.parse(line); } catch { return; }
    const callback = pending.get(reply.id);
    if (!callback) return;
    pending.delete(reply.id);
    if (reply.error) callback.reject(new Error('Codex conversation read failed'));
    else callback.resolve(reply.result);
  });
  app.on('close', () => fail(new Error('Codex conversation reader closed')));
  app.on('error', fail);
  app.stdin.on('error', fail);
  function call(method, params) {
    if(closedError)return Promise.reject(closedError);
    return new Promise((resolve,reject) => {
      pending.set(++id,{resolve,reject});
      app.stdin.write(JSON.stringify({id,method,params}) + '\n');
    });
  }
  try {
    await call('initialize',{clientInfo:{name:'draft-preview-context',version:'2.0'}});
    app.stdin.write(JSON.stringify({method:'initialized'}) + '\n');
    return await operation(call);
  } finally {
    reader.close();
    app.stdin.end();
    app.kill();
  }
}

export async function availableModel(model) {
  return withReader(undefined,async call=>{
    let cursor;
    const cursors=new Set();
    do {
      const page=await call('model/list',{includeHidden:true,...(cursor?{cursor}:{})});
      if(!Array.isArray(page.data))throw new Error('Model catalog unavailable');
      const found=page.data.find(entry=>model ? entry.model===model || entry.id===model : !entry.hidden && (entry.model || entry.id));
      if(found)return found;
      cursor=page.nextCursor;
      if(cursor && cursors.has(cursor))throw new Error('Invalid model cursor');
      cursors.add(cursor);
    } while(cursor);
    return null;
  });
}

export async function readThread(threadId, {signal} = {}) {
  if (!chatIdPattern.test(threadId ?? '')) throw new Error('Invalid conversation binding');
  return withReader(signal, async call=>{
    const meta = await call('thread/read',{threadId,includeTurns:false});
    if (meta.thread?.id !== threadId) throw new Error('Wrong chat context');
    const history = await call('thread/turns/list',{threadId,itemsView:'full',sortDirection:'desc',limit:24});
    if (!Array.isArray(history.data)) throw new Error('Missing conversation history');
    return { messages: messagesFromTurns([...history.data].reverse()) };
  });
}
