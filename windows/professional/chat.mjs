import {existsSync,realpathSync,openSync,readSync,closeSync,fstatSync} from 'node:fs';
import {homedir} from 'node:os';
import {isAbsolute,basename,resolve,relative,sep} from 'node:path';
import {fileURLToPath} from 'node:url';
import {match,eligible,render,contextual} from './expertise.mjs';

// Explicitly enabled only. No directory search, persistence or network calls.
export function recent(input,root=process.env.CODEX_HOME||resolve(homedir(),'.codex')) {
  const {transcript_path:file,session_id:id}=input;
  if(!file || !/^[\da-f]{8}(?:-[\da-f]{4}){3}-[\da-f]{12}$/i.test(id??''))return [];
  let fd;
  try {
    const sessions=realpathSync(resolve(root,'sessions'));
    const actual=realpathSync(file);
    const path=relative(sessions,actual);
    if(isAbsolute(path)||path.split(sep).includes('..')||!basename(actual).endsWith('-'+id+'.jsonl'))return [];
    fd=openSync(actual,'r');
    const stat=fstatSync(fd);
    if(!stat.isFile())return [];
    function segment(start,end) {
      const b=Buffer.alloc(end-start);
      const n=readSync(fd,b,0,b.length,start);
      return b.toString('utf8',0,n);
    }
    const header=segment(0,Math.min(8192,stat.size)).split('\n')[0];
    if(!header.includes('"session_meta"')||!header.includes('"id":"'+id+'"'))return [];
    const items=[];
    for(const line of segment(Math.max(0,stat.size-3145728),stat.size).split('\n').reverse()){
      if(line.length>24000||!/"type":"(?:message|user_message|agent_message)"/.test(line.slice(0,460)))continue;
      let event;
      try{event=JSON.parse(line);}catch{continue;}
      const p=event.payload;
      if(!p||p.phase==='commentary')continue;
      let role,text;
      if(event.type==='response_item'&&p.type==='message'&&['user','assistant'].includes(p.role)){
        role=p.role;
        text=(p.content??[]).filter(v=>v.type===(role==='user'?'input_text':'output_text')).map(v=>v.text).join('\n');
      }else if(event.type==='event_msg'&&['user_message','agent_message'].includes(p.type)){
        role=p.type==='user_message'?'user':'assistant'; text=p.message;
      }
      if(!eligible(text)||text.trim()===input.prompt.trim()||items.some(m=>m.text===text))continue;
      items.unshift({role,text});
      if(items.length>=4)break;
    }
    return items;
  } catch {return [];} finally {if(fd!=null)closeSync(fd);}
}
export function respond(input,withHistory=false){
  if(input?.hook_event_name!=='UserPromptSubmit'||!eligible(input.prompt))return null;
  const history=withHistory&&contextual(input.prompt)?recent(input):[];
  const additionalContext=render(match(input.prompt,history,{limit:3}));
  return additionalContext?{hookSpecificOutput:{hookEventName:'UserPromptSubmit',additionalContext}}:null;
}
const entry=fileURLToPath(import.meta.url);
if(process.argv[1]&&existsSync(process.argv[1])&&realpathSync(process.argv[1])===realpathSync(entry)){
  try{
    const withHistory=process.argv.includes('--with-history');
    if(process.argv.includes('--print-config')){
      const script=entry.replaceAll('\\','/');
      if(/["$\x60%!\r\n]/.test(script))throw new Error('Choose a simple installation path.');
      const command='node "'+script+'"'+(withHistory?' --with-history':'');
      console.log(JSON.stringify({hooks:{UserPromptSubmit:[{hooks:[{type:'command',command,timeout:3}]}]}},null,2));
    }else{
      let body='';
      process.stdin.setEncoding('utf8');
      for await(const part of process.stdin){body+=part;if(body.length>160000)break;}
      const result=respond(JSON.parse(body),withHistory);
      if(result)process.stdout.write(JSON.stringify(result));
    }
  }catch{if(process.argv.includes('--print-config')){console.error('Cannot print configuration. Check the local path.');process.exitCode=1;}}
}
