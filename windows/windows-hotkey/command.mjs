import { resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import {cards} from '../professional/expertise.mjs';
import { parseChatLink, readThread } from '../professional/context.mjs';
import { rewriteProfessional, validateInput } from '../professional/workflow.mjs';

const localChat = /^codex:\/\/threads\/[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}$/i;
const sensitive = /(?:password|secret|token|api[_ -]?key|密码|密钥)\s*[:=：]\s*\S+|-----BEGIN [^\n]*PRIVATE KEY-----|\b(?:github_pat_|gh[pousr]_|sk-(?:proj-)?)[A-Za-z0-9_-]{12,}|https?:\/\/\S*[?&](?:token|signature|password|secret|key)=\S*/iu;
const controls = /[\u0000-\u0008\u000b\u000c\u000e-\u001f\u007f]/u;

// Only used if the visible part of a long chat contains a reply but no sent prompt.
// No screen text or draft goes into the reader and it never invokes the model.
export async function chatMarkers({link},read=readThread) {
  if (typeof link !== 'string' || !localChat.test(link)) throw new Error('chat');
  const threadId=parseChatLink(link);
  const {messages}=await read(threadId);
  const items=new Set();
  for(const message of messages.slice(-12).reverse()) {
    if(!['user','assistant'].includes(message.role)) continue;
    for(const line of message.text.split(/\r?\n/).reverse()) {
      if(sensitive.test(line) || controls.test(line) || /https?:\/\/|codex:\/\/|^\s*[\x60~]{3}/i.test(line)) continue;
      const clean=line.replace(/^\s*(?:[-#>]+|\d+[.)])\s*/,'').replace(/[*_~\x60]/g,'').trim();
      if(clean.length<14)continue;
      items.add(clean.slice(0,96));
      if(items.size>=20)break;
    }
    if(items.size>=20)break;
  }
  return {threadId,text:JSON.stringify([...items])};
}

const preview = (input,scope)=>rewriteProfessional(input,{...scope,previewOnly:true});
export async function rewriteForWindows({ link, draft, mode = 'auto' }, rewrite = preview) {
  if (typeof link !== 'string' || !localChat.test(link)) throw new Error('chat');
  const threadId = parseChatLink(link);
  if (typeof draft !== 'string' || controls.test(draft) || sensitive.test(draft)) throw new Error('private');
  const input = validateInput({draft, mode, useChat:true, useProfile:true, useKnowledge:true});
  const result = await rewrite(input, {authorizedThreadId:threadId});
  if (!['bound','no-match'].includes(result.evidence?.chatState)) throw new Error('chat');
  if (result.checks?.some(({state}) => state === 'check')) throw new Error('constraint');
  const text = result.rewritten;
  if (typeof text !== 'string' || !text.trim() || text.length > 6000 || controls.test(text) || sensitive.test(text)) {
    throw new Error('unsafe-result');
  }
  // Labels only come from the verified local catalog, never the model or the transcript.
  const allowed=new Set(cards.map(c=>c.title));
  const references=[...new Set((result.evidence?.retrievedKnowledge??[]).map(k=>k.section).filter(name=>allowed.has(name)))].slice(0,3);
  return references.length?{threadId,text,references}:{threadId,text};
}

if (process.argv[1] && fileURLToPath(import.meta.url) === resolve(process.argv[1])) {
  try {
    process.stdin.setEncoding('utf8');
    let incoming = '';
    for await (const part of process.stdin) {
      incoming += part;
      if (incoming.length > 48000) throw new Error('length');
    }
    const processInput = process.argv[2] === '--markers' ? chatMarkers : rewriteForWindows;
    const data = await processInput(JSON.parse(incoming.replace(/^\uFEFF/,'')));
    process.stdout.write(JSON.stringify(data));
  } catch (error) {
    const kind = error.contextUnavailable ? 'chat' : error.name === 'AbortError' || error.name === 'TimeoutError' ? 'timeout' : error.message;
    const reason = ['auth','rate-limit','model','network','cli','chat','private','constraint','unsafe-result','length','timeout'].includes(kind) ? kind : 'unavailable';
    process.stdout.write(JSON.stringify({error: reason}));
    process.exitCode = 1;
  }
}
