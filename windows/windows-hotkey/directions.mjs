import {writeFile} from 'node:fs/promises';
import {methods,presetGroups} from '../professional/presets.mjs';

const favorites=['auto','short','deep','plan','blindspots'];
const items=[{id:'auto',label:'智能改写',description:'根据当前聊天和写作规则整理草稿。',group:'常用'}];
for(const group of presetGroups){
  for(const id of group.ids){
    const {label,description}=methods[id];
    items.push({id,label,description,group:group.label});
  }
}
const csString=(value)=>JSON.stringify(value);
const lines=items.map(({id,label,description,group})=>
  '            new Direction('+[id,label,description,group].map(csString).join(', ')+'),');
const code = [
  '// Generated from professional/presets.mjs by directions.mjs.',
  'using System.Linq;',
  'namespace DraftPreviewApp {',
  '    internal sealed class Direction {',
  '        internal readonly string Id, Label, Description, Group;',
  '        internal Direction(string id,string label,string description,string group) {',
  '            Id=id; Label=label; Description=description; Group=group;',
  '        }',
  '    }',
  '    internal static class Directions {',
  '        internal static readonly Direction[] All = {',...lines,
  '        };',
  '        internal static readonly string[] Favorites = {'+favorites.map(csString).join(', ')+'};',
  '        internal static Direction Find(string id) { return All.First(x=>x.Id==id); }',
  '    }',
  '}',
];
await writeFile(new URL('./Directions.cs',import.meta.url),code.join('\n')+'\n');
