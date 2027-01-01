// Pass the catalog.json produced by editor.py static. No browser required.
import assert from 'node:assert/strict';
import {readFileSync} from 'node:fs';
import {basicErrors} from './web/fields.js';

const {files}=JSON.parse(readFileSync(process.argv[2],'utf8'));
const sources=new Map(files.map(f=>[f.path,f.value]));
const get=path=>sources.get(path);
for(const {path,value} of files){
  const issues=basicErrors({path,value,get});
  assert.deepEqual(issues,[],path+' '+issues.join(' '));
}
const repeated=[{id:'door'},{id:'door'}];
assert.deepEqual(basicErrors({path:'test',value:{effects:repeated}}),[]);
assert.match(basicErrors({path:'test',value:{actions:repeated}}).join(),/Duplicate ID/);

let rejected=0;
function reject(path,...mutations){
  for(const mutate of mutations){
    const value=structuredClone(get(path));
    mutate(value);
    assert.ok(basicErrors({path,value,get}).length,path+' accepted '+mutate);
    rejected++;
  }
}
const equipment=files.find(f=>f.path.startsWith('equipment/')&&f.value.some?.(i=>i.id==='rope'));
reject(equipment.path,
  a=>a[0].city_price_kreuzer=0, a=>a[0].city_price_kreuzer=1.5,
  a=>a[0].rural_price_kreuzer=-1, a=>a[0].rural_price_kreuzer=2147483648,
  a=>Object.assign(a[0],{rural_price_kreuzer:null,rural_price_is_minimum:true}),
  a=>a.find(i=>i.id==='rope').city_price_is_minimum=true);
reject('balance/economy.json',v=>v.starting_sechser=35791395,v=>v.discounts=[{points:1,percent:100}],
  v=>v.discounts=[{points:3,percent:5},{points:3,percent:10}]);
reject('balance/weekly-pay.json',v=>v.Adventurer.improved=v.Adventurer.standard-1);
reject('balance/services.json',a=>a[0].silver=0,a=>a[0].site_id='tavern',
  a=>a.find(s=>s.service==='Treatment').beds=1);
reject('characters/recruitment.json',
  v=>v.advertised_fee_sechser=v.call_fee_sechser-1,v=>v.preferred_faces=v.class_draw_faces,
  v=>v.base_retainer_places=101,v=>v.specialist_base_weight=0,v=>v.specialist_repeat_bonus=-1,
  v=>v.fighter_archer_one_in=1,v=>v.target_chances.Fighter=6,v=>delete v.target_chances.Cleric,
  v=>v.any_occupation.first=5,v=>v.any_class.more=6,v=>v.any_class.advertised_first=0);
for(const line of ['[NAME] fell.', 'A\nB', 'Repeated', ' ']){
  assert.ok(basicErrors({path:'journal/test.json',value:{Test:['Repeated',line]}}).length);
  rejected++;
}
console.log(files.length+' clean documents, '+rejected+' rejected edits, duplicate ID and repeated effect checks passed.');
