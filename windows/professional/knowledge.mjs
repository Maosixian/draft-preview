import {cards,match,eligible,contextual} from './expertise.mjs';
import { createHash } from 'node:crypto';
import { mkdir } from 'node:fs/promises';
import { DatabaseSync } from 'node:sqlite';
import { fileURLToPath } from 'node:url';
import { readPublishedKnowledge } from '../rewrite.mjs';

const revision = '761b726dd34fb83930e26aab4e9ac3899aa1fa78';
const modelFolder = fileURLToPath(new URL('./model-cache/', import.meta.url));
const dataDir = new URL('./runtime/', import.meta.url);
const digest = (text) => createHash('sha256').update(text).digest('hex');

export function chunkReferences(references) {
  return references.flatMap(({ name, text }) => {
    const sections = text.split(/^## /m).slice(1);
    return sections.flatMap((section) => {
      const [title, ...textLines] = section.trim().split(/\r?\n/);
      const blocks = [];
      if (name.includes('ui-ux')) {
        const items = textLines.filter((line) => line.includes('｜'));
        for (let i = 0; i < items.length; i += 4) blocks.push(items.slice(i,i+4).join('\n'));
        if (!blocks.length) blocks.push(textLines.join('\n').trim());
      } else if (name.includes('domains')) {
        const definitions = textLines.filter((line) => !line.startsWith('应用：')).join(' ').split('；');
        for (let i = 0; i < definitions.length; i += 6) blocks.push(definitions.slice(i,i+6).join('；'));
        const application = textLines.find((line) => line.startsWith('应用：'));
        if (application) blocks.push(application);
      } else {
        blocks.push(textLines.join('\n').trim());
      }
      return blocks.filter((text) => text.trim()).map((text) => ({
        id:'k' + digest(name + '\0' + title + '\0' + text).slice(0,12),
        name, section:title.trim(), text:text.trim(),
      }));
    });
  });
}

export function rankVectors(query, rows, limit = 5) {
  return rows.map(({vector,...rest}) => {
    let score = 0;
    if (vector.length !== query.length) return { ...rest, score: -1 };
    for (let i=0;i<query.length;i++) score += query[i] * vector[i];
    return {...rest,score};
  }).sort((a,b) => b.score - a.score).slice(0,limit);
}

let pipelinePromise;
export function prepareEncoder() {
  if (!pipelinePromise) pipelinePromise = import('@huggingface/transformers').then(async ({env,pipeline}) => {
    env.localModelPath = modelFolder;
    env.allowRemoteModels = false;
    env.allowLocalModels = true;
    env.useFSCache = false;
    return pipeline('feature-extraction','Xenova/multilingual-e5-small',{
      device:'cpu',dtype:'q8',local_files_only:true, session_options:{intraOpNumThreads:3,interOpNumThreads:1},
    });
  }).catch((error) => {
    pipelinePromise = null;
    throw error;
  });
  return pipelinePromise;
}

async function embed(items, type) {
  const extractor = await prepareEncoder();
  const result = await extractor(items.map((text) => type + ': ' + text),{pooling:'mean',normalize:true});
  return result.tolist().map((row) => Float32Array.from(row));
}

let cached;
let building;
async function loadIndex() {
  const published=await readPublishedKnowledge();
  const methods=cards.map(c=>({
    id:c.id,name:'references/methods.json',section:c.title,
    text:c.action+'。验收时'+c.check+'。',signals:c.signals.slice(0,8).join(' ').replaceAll('&',' '),
  }));
  const approved=[...methods,...chunkReferences(published)];
  const key = digest(revision + '\n' + approved.map(({id,text,signals}) => id+' '+text+' '+(signals??'')).join('\n'));
  if (cached?.key === key) return cached.rows;
  if (building) return building;
  building = (async () => {
    await mkdir(dataDir,{recursive:true});
    const db = new DatabaseSync(fileURLToPath(new URL('knowledge.sqlite',dataDir)));
    try {
      db.exec('PRAGMA busy_timeout=4500; CREATE TABLE IF NOT EXISTS vector_chunks (revision TEXT NOT NULL, id TEXT NOT NULL, name TEXT NOT NULL, section TEXT NOT NULL, content TEXT NOT NULL, vector BLOB NOT NULL, PRIMARY KEY(revision,id));');
      const existing = db.prepare('SELECT id,name,section,content,vector FROM vector_chunks WHERE revision=?').all(key);
      if (existing.length === approved.length) {
        cached = { key, rows:existing.map((item) => ({
          id:item.id,name:item.name,section:item.section,text:item.content,
          vector:new Float32Array(item.vector.buffer.slice(item.vector.byteOffset,item.vector.byteOffset + item.vector.byteLength)),
        })) };
        return cached.rows;
      }
      const rows = [];
      for (let i=0; i<approved.length; i += 8) {
        const batch = approved.slice(i,i+8);
        const vectors = await embed(batch.map(({section,text,signals}) => section + ' · ' + (signals??'') + ' · ' + text),'passage');
        rows.push(...batch.map((item,j) => ({...item,vector:vectors[j]})));
      }
      db.exec('BEGIN IMMEDIATE');
      try {
        const insert = db.prepare('INSERT OR REPLACE INTO vector_chunks VALUES(?,?,?,?,?,?)');
        for (const row of rows) insert.run(key,row.id,row.name,row.section,row.text,Buffer.from(row.vector.buffer));
        db.exec('COMMIT');
      } catch (error) {
        db.exec('ROLLBACK');
        throw error;
      }
      cached = { key,rows };
      return rows;
    } finally {
      db.close();
    }
  })();
  try { return await building; } finally { building = null; }
}

export async function vectorCount() {
  return (await loadIndex()).length;
}

// Explicit matches and verified same-chat references lead. A weak vector hit
// cannot displace a concrete instruction or pull an unrelated project into scope.
export function combineMethods(query,history,ranked) {
  const scores=new Map(ranked.map(r=>[r.id,r.score]));
  const direct=match(query,history,{scores,limit:4});
  const byId=new Map(ranked.map(r=>[r.id,r]));
  const results=direct.map(hit=>({...byId.get(hit.id),id:hit.id,section:hit.title,
    name:'references/methods.json',text:hit.action+'。验收时'+hit.check+'。',
    source:hit.source,score:scores.get(hit.id)??0,domain:hit.domain}));
  if(results.length)return results;
  // Require a strong, separated semantic candidate for an unseen paraphrase.
  const [best,next]=ranked;
  if(query.length>=6 && best?.score>=0.875 && best.score-(next?.score??0)>=0.012)
    return [{...best,source:'vector'}];
  return [];
}

export async function retrieveKnowledge(query,history=[]) {
  if(!eligible(query))return [];
  const rows=await loadIndex();
  const clues=(contextual(query)?history:[]).filter(x=>x.role==='user').slice(-2).map(x=>x.text.slice(0,180)).join('\n');
  const [vector]=await embed([query.slice(0,1100)+(clues?'\n'+clues:'')],'query');
  return combineMethods(query,history,rankVectors(vector,rows,rows.length));
}
