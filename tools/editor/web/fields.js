import {el,pretty,icon,btn} from './ui.js';

const labelFor=(key,i)=>Array.isArray(key)?'Entry '+(Number(i)+1):pretty(i);
function shortLabel(record,index){
  const name=record?.name||record?.trait||record?.id||record?.kind||record?.title||record?.speaker;
  return typeof name==='string'?pretty(name):'Entry '+(index+1);
}

const restoring=new WeakMap();

// The form walks source fields, never resolving or rewriting pack directives.
export function renderFields(host,ctx){
  const journal=ctx.path.startsWith('journal/');
  const wrap=el('div','fields');
  let jump, fieldIndex=0;
  // Keep the open folders across the synchronous refresh, even in nested lists.
  const expanded=restoring.get(host);
  function refresh(trail,index){
    const at=JSON.stringify([...trail,String(index)]);
    restoring.set(host,new Set([...wrap.querySelectorAll('details[open]')].map(row=>row.dataset.key)));
    try{ctx.refresh()}finally{restoring.delete(host)}
    const target=[...host.querySelectorAll('[data-key]')].find(e=>e.dataset.key===at);
    target?.focus();
  }
  function populate(parent,root,trail=[]){
    const keys=Object.keys(root);
    if(!trail.length&&keys.length>=8){
      jump=el('select','',new Option('Choose an entry…',''));
      jump.setAttribute('aria-label','Jump to');
      parent.append(el('div','field',el('span','','Jump to'),jump));
      jump.onchange=()=>{
        if(!jump.value)return;
        const row=parent.children[Number(jump.value)+1];
        if(row.tagName==='DETAILS')row.open=true;
        const target=row.querySelector('summary,input,textarea,select');
        target.focus();
        target.scrollIntoView({block:'center'});
        jump.value='';
      };
    }
    for(const [key,value] of Object.entries(root)){
      const label=labelFor(root,key);
      const at=JSON.stringify([...trail,key]);
      const title=Array.isArray(root)?(typeof value==='string'?value:shortLabel(value,Number(key))):label;
      if(jump&&!trail.length)jump.add(new Option(title.slice(0,70),String(jump.length-1)));
      if(value!==null&&typeof value==='object'){
        const many=Object.keys(value).length;
        const row=el('details','folder');
        row.dataset.key=at;
        row.append(el('summary','',icon('next'),el('strong','',title),el('small','',String(many))));
        const group=el('div','children');
        row.append(group);
        const load=()=>{if(!group.childElementCount)populate(group,value,[...trail,key])};
        row.ontoggle=()=>{if(row.open)load()};
        const first=Array.isArray(root)?key==='0':!trail.length&&(keys.length<=6&&many<=8||journal&&key===keys[0]);
        if(expanded?expanded.has(at):first||ctx.match?.(value)||ctx.match?.(key)){
          row.open=true;load();
        }
        parent.append(row);
        continue;
      }
      const field=el('div','field');
      const string=typeof value==='string';
      const long=string&&(journal||value.length>40||value.includes('\n')||/^(report|text|speech|reply|context|cue|opening|request|decline|welcome)$/.test(key));
      const options=equipmentPath(ctx.path)&&trail.length===1&&Object.hasOwn(equipmentOptions,key)?equipmentOptions[key]:null;
      const input=el(options?'select':long?'textarea':'input');
      input.dataset.key=at;
      if(options){
        if(!options.includes(value))input.add(new Option('Choose…',''));
        for(const choice of options)input.add(new Option(pretty(choice),choice));
      }
      input.setAttribute('aria-label',label);
      if(typeof value==='boolean'){
        input.type='checkbox';input.checked=value;
      }else{
        if(typeof value==='number'){input.type='number';input.step='any'}
        input.value=value===null?'null':value;
        input.readOnly=value===null||key.startsWith('$')||key==='id';
        if(input.readOnly)input.title='Preserved source value';
        if(long){input.rows=Math.min(9,Math.max(2,Math.ceil(value.length/52)));field.classList.add('long')}
      }
      input.oninput=()=>{
        if(input.type==='number'&&!Number.isFinite(input.valueAsNumber)){
          input.setCustomValidity('Enter a number.');return;
        }
        input.setCustomValidity('');
        root[key]=input.type==='checkbox'?input.checked:input.type==='number'?input.valueAsNumber:input.value;
        if(jump&&!trail.length&&Array.isArray(root)&&string)jump.options[Number(key)+1].text=input.value.slice(0,70);
        if(key==='name'&&Array.isArray(ctx.value)&&trail.length===1){
          const heading=parent.closest('details').querySelector('summary strong');
          heading.textContent=shortLabel(root,Number(trail[0]));
          if(jump)jump.options[Number(trail[0])+1].text=heading.textContent.slice(0,70);
        }
        ctx.change();
      };
      input.onblur=()=>{if(!input.validity.valid){input.value=root[key];input.setCustomValidity('')}};
      input.id='source-field-'+(++fieldIndex);
      const caption=el('label','',label);
      caption.htmlFor=input.id;
      field.append(el('span','',caption),input);
      if(Array.isArray(root)&&string&&root.length>1){
        const remove=btn('',()=>{root.splice(+key,1);refresh(trail,Math.min(+key,root.length-1))},'square','trash');
        remove.title='Remove '+label.toLowerCase();remove.setAttribute('aria-label',remove.title);
        field.append(remove);
      }
      parent.append(field);
    }
    if(Array.isArray(root)&&root.length&&root.every(x=>typeof x==='string')){
      parent.append(btn(journal?'Add alternative':'Add entry',()=>{root.push('');refresh(trail,root.length-1)},'btn inline','plus'));
    }
  }
  populate(wrap,ctx.value);
  if(journal)host.append(el('p','hint','Use [Name] at the start or [name] within a sentence. Adding or removing alternatives can change older journal entries.'));
  host.append(wrap);
}

const maxInt=2147483647;
const maxSechser=Math.floor(maxInt/60);
const integer=(n,min=1,max=maxInt)=>Number.isInteger(n)&&n>=min&&n<=max;
const filled=s=>typeof s==='string'&&s.trim().length>0;
const hires=['Adventurer','Linkboy','Labourer','Infantry','Marksman','Polearm'];
const targets=['Fighter','Specialist','Magic-User','Cleric',...hires.slice(1)];
const categories=['gear','container','food','armour','melee','ranged','ammunition','firearm','firearm-accessory','animal','vehicle','curiosity'];
const equipmentOptions={
  category:categories,purchase_kind:['stock','commission'],load_kind:['ordinary','oversized','metal-armour','heavy-armour']
};
const equipmentPath=path=>path.startsWith('equipment/vogelfrei/items/');

function checkEquipment(items,errors){
  if(!Array.isArray(items))return errors.push('Expected an equipment list.');
  for(const [i,item] of items.entries()){
    const name=filled(item?.name)?item.name:'Item '+(i+1);
    if(!filled(item?.name)||!filled(item.unit))errors.push(name+' needs a name and a unit.');
    if(!integer(item?.city_price_kreuzer))errors.push(name+' needs a positive whole city price in Kreuzer.');
    if(item?.rural_price_kreuzer==null?item?.rural_price_is_minimum:!integer(item.rural_price_kreuzer))
      errors.push(name+' needs a positive whole rural price or no price with minimum unchecked.');
    for(const [key,options] of Object.entries(equipmentOptions)){
      if(!options.includes(item?.[key]))errors.push(name+' needs a valid '+pretty(key).toLowerCase()+'.');
    }
    if(['rope','torch','rations','lantern','pole','lamp-oil'].includes(item?.id)&&
      (item.purchase_kind!=='stock'||item.city_price_is_minimum||item.load_kind!==(item.id==='pole'?'oversized':'ordinary')||
       !['gear','container','food','curiosity','animal'].includes(item.category)))
      errors.push(name+' must keep its preparation load and fixed-price market stock.');
  }
}

function checkRecruitment(v,errors){
  if(!integer(v.call_fee_sechser,1,maxSechser)||!integer(v.advertised_fee_sechser,v.call_fee_sechser,maxSechser))
    errors.push('Use positive whole search fees up to '+maxSechser+' Sechser. Advertising must cost at least the ordinary fee.');
  if(!integer(v.base_retainer_places,0,100))errors.push('Base retainer places must be 0–100.');
  if(!integer(v.specialist_base_weight,1,10000)||!integer(v.specialist_repeat_bonus,0,10000))
    errors.push('Specialist base weight must be 1–10000 and repeat bonus 0–10000.');
  if(!integer(v.fighter_archer_one_in,2))errors.push('Fighter archer one in must be at least 2.');
  if(!integer(v.class_draw_faces,2,100)||!integer(v.preferred_faces,1,v.class_draw_faces-1))
    errors.push('Use 2–100 class draw faces and leave at least one face for each choice.');
  const odds=v.target_chances;
  if(Object.keys(odds??{}).some(k=>!targets.includes(k)))errors.push('Unknown recruitment target.');
  for(const id of targets)if(!integer(odds?.[id],1,5))errors.push(id+' must have 1–5 chances in six.');
  for(const key of ['any_class','any_occupation']){
    const c=v[key], occupation=key==='any_occupation';
    if(!integer(c?.first,occupation?6:1,6)||!integer(c?.advertised_first,c.first,6))
      errors.push(pretty(key)+' needs '+(occupation?'6':'1–6')+' chances in six for the first applicant. Advertising cannot lower the odds.');
    if(!integer(c?.more,0,5)||!integer(c?.advertised_more,c.more,5))
      errors.push(pretty(key)+' needs 0–5 chances in six for extra applicants. Advertising cannot lower the odds.');
  }
}

function checkServices(ctx,errors){
  const sites=ctx.get?.('world/city-sites.json'), rows=ctx.value;
  const services=['Lodging','Cellar','Principles','Folio','Ale','Treatment'];
  if(!Array.isArray(rows)||rows.length!==services.length||services.some(s=>!rows.some(r=>r?.service===s)))
    return errors.push('Keep one entry for each town service.');
  const extras=['lead_watches','beds','daily_income','daily_cost','research_value'];
  for(const row of rows){
    if(!filled(row.name)||!integer(row.silver))errors.push(row.service+' needs a name and a positive whole price in Sechser.');
    if(Array.isArray(sites)&&!sites.some(s=>s?.id===row.site_id&&s.watch_cost===1))errors.push(row.service+' needs a site that costs one watch.');
    if(extras.some(k=>k in row&&!integer(row[k],0,k==='lead_watches'?maxInt-1:maxInt))||(!row.daily_income&&row.daily_cost))
      errors.push(row.service+' needs nonnegative whole terms and income to cover any daily cost.');
    if(row.service==='Treatment'&&extras.some(k=>row[k]))errors.push('Treatment has a price per patient per day only.');
  }
}

export function basicErrors(ctx){
  const {path,value}=ctx;
  const errors=[];
  if(!value||typeof value!=='object')return ['The document must be an object or array.'];
  function walk(v,trail,key){
    if(v&&typeof v==='object'){
      // Effect IDs point at targets. Several effects may change the same target.
      if(Array.isArray(v)&&key!=='effects'){
        const ids=v.map(x=>x?.id).filter(x=>x!==undefined);
        if(ids.some(id=>!filled(id)))errors.push('Missing ID in '+(trail||'this list')+'.');
        if(new Set(ids).size<ids.length)errors.push('Duplicate ID in '+(trail||'this list')+'.');
      }
      for(const [k,item] of Object.entries(v))walk(item,trail?trail+' · '+k:k,k);
    }else if(typeof v==='number'&&!Number.isFinite(v))errors.push('Invalid number in '+trail);
  }
  walk(value,'');
  if(equipmentPath(path))checkEquipment(value,errors);
  if(path==='balance/economy.json'){
    const limits={starting_sechser:maxSechser,work_sechser:maxInt,starting_beds:maxInt,
      max_treatment_days:Math.floor(maxInt/4),commission_watches:maxInt-1};
    for(const [key,max] of Object.entries(limits)){
      if(!integer(value[key],1,max))errors.push(pretty(key)+' must be a whole number from 1 to '+max+'.');
    }
    if(!Array.isArray(value.discounts)||value.discounts.some((d,i,all)=>
      !integer(d?.points,(all[i-1]?.points??0)+1)||!integer(d?.percent,(all[i-1]?.percent??0)+1,99)))
      errors.push('Discounts need increasing points and percentages from 1 to 99.');
  }
  if(path==='balance/services.json')checkServices(ctx,errors);
  if(path==='balance/weekly-pay.json'){
    if(Object.keys(value).some(k=>!hires.includes(k)))errors.push('Unknown hire kind.');
    for(const kind of hires){
      const row=value[kind];
      if(!integer(row?.standard,1,maxSechser)||!integer(row?.improved,row.standard,maxSechser))
        errors.push(kind+' needs positive weekly pay up to '+maxSechser+' Sechser and improved pay at least as high as standard.');
    }
  }
  if(path==='characters/recruitment.json')checkRecruitment(value,errors);
  if(path.startsWith('dialogue/')&&!path.includes('/scenes/')&&Object.values(value).some(v=>typeof v==='string'&&!v.trim()))errors.push('Complete the empty fields.');
  if(path.startsWith('journal/')){
    if(!Object.keys(value).length)errors.push('Add a journal action.');
    for(const [action,pool] of Object.entries(value)){
      if(!Array.isArray(pool)||!pool.length||new Set(pool).size!==pool.length||
         pool.some(t=>!filled(t)||/[\[\]\r\n]/.test(t.replace(/\[[Nn]ame\]/g,''))))
        errors.push(pretty(action)+' needs distinct, nonblank single lines. Only [Name] and [name] are allowed in brackets.');
    }
  }
  return errors;
}

// MoneyText.FromKreuzer uses 60 Kreuzer per Sechser and ten Sechser per Gulden.
function money(kr){
  if(!integer(kr))return '—';
  return [[Math.floor(kr/600),'Gulden'],[Math.floor(kr/60)%10,'Sechser'],[kr%60,'Kreuzer']]
    .filter(([n])=>n).map(pair=>pair.join(' ')).join(' ');
}
const silver=n=>integer(n)?money(n*60):'—';

export function previewFields(host,ctx){
  const data=ctx.value;
  const prose=el('div','prose');
  host.append(prose);
  const paragraph=(name,text)=>{
    if(typeof text==='string'&&text)prose.append(el('p','',el('strong','',typeof name==='string'?name:''),text));
  };
  if(ctx.path.startsWith('dialogue/')&&!ctx.path.endsWith('/pack.json')){
    if(Array.isArray(data.lines))for(const line of data.lines)paragraph('',line);
    else if(Array.isArray(data.exchanges)){
      for(const item of data.exchanges){
        paragraph(data.title,item?.speech);paragraph('Elsbeth',item?.reply);
      }
      paragraph(data.title,data.closing);
    }else{
      paragraph(data.name,data.opening);paragraph('Elsbeth',data.question);paragraph(data.name,data.request);
      paragraph('Accept',data.welcome);paragraph('Decline',data.decline);paragraph('',data.terms);
    }
  }else if(ctx.path.startsWith('journal/')){
    for(const [action,lines] of Object.entries(data)){
      if(Array.isArray(lines))paragraph(pretty(action),lines.map(s=>String(s).replace(/\[[Nn]ame\]/g,'Juliana')).join('\n'));
    }
  }else if(Array.isArray(data)&&equipmentPath(ctx.path)){
    for(const item of data){
      if(!item)continue;
      const price=place=>{
        const n=item[place+'_price_kreuzer'];
        if(place==='rural'&&n==null)return 'Unavailable';
        return (item[place+'_price_is_minimum']?'From ':'')+money(n);
      };
      paragraph(item.name,'City · '+price('city')+'\nRural · '+price('rural')+'\n'+pretty(item.purchase_kind)+' · '+item.unit+' · '+pretty(item.load_kind));
    }
  }else if(ctx.path==='balance/economy.json'){
    paragraph('Starting purse',silver(data.starting_sechser)+' · '+data.starting_beds+' beds');
    paragraph('Work at the inn',silver(data.work_sechser)+' per watch, paid at dawn');
    paragraph('Commission',data.commission_watches+' watches after purchase');
    paragraph('Treatment','Up to '+data.max_treatment_days+' days per booking');
    if(Array.isArray(data.discounts))paragraph('Discounts',data.discounts.map(d=>d?.points+' points · '+d?.percent+'% off').join('\n')||'Disabled');
  }else if(ctx.path==='balance/weekly-pay.json'){
    for(const [role,pay] of Object.entries(data))paragraph(role,'Standard · '+silver(pay?.standard)+'\nImproved · '+silver(pay?.improved));
  }else if(ctx.path==='balance/services.json'&&Array.isArray(data)){
    for(const service of data)if(service){
      const terms=[silver(service.silver)+(service.service==='Treatment'?' per patient per day':'')];
      if(service.lead_watches)terms.push(service.lead_watches+' watches');
      if(service.beds)terms.push(service.beds+' extra beds');
      if(service.research_value)terms.push(service.research_value+' research');
      if(service.daily_income)terms.push(silver(service.daily_income)+' daily income');
      if(service.daily_cost)terms.push(silver(service.daily_cost)+' daily cost');
      paragraph(service.name,terms.join(' · '));
    }
  }else if(ctx.path==='characters/recruitment.json'){
    paragraph('Search fee',silver(data.call_fee_sechser)+' · '+silver(data.advertised_fee_sechser)+' advertised');
    for(const key of ['any_class','any_occupation']){
      const c=data[key];
      if(c)paragraph(pretty(key),'First applicant · '+c.first+'/6, advertised '+c.advertised_first+'/6\nEach extra · '+c.more+'/6, advertised '+c.advertised_more+'/6');
    }
    paragraph('Targeted searches',Object.entries(data.target_chances??{}).map(([id,n])=>id+' · '+n+'/6, advertised '+(n+1)+'/6').join('\n'));
    paragraph('Class selection',data.preferred_faces+' in '+data.class_draw_faces+' for the higher-ranked class');
    paragraph('Retainers',data.base_retainer_places+' places before Leadership');
  }else if(Array.isArray(data)&&ctx.path.startsWith('spells/')){
    for(const spell of data)paragraph(spell.name,spell.context);
  }else if(typeof data.cue==='string'){
    paragraph(pretty(data.kind||'Encounter'),data.cue);
    for(const choice of data.choices||[])paragraph(pretty(choice.id),choice.result?.report||choice.success?.report);
  }else{
    const rows=(v,prefix='')=>{
      for(const [k,child] of Object.entries(v)){
        const label=prefix+labelFor(v,k);
        if(child&&typeof child==='object'){
          if(Array.isArray(child)&&child.every(x=>typeof x!=='object'))paragraph(label,child.join(', '));
          else rows(child,label+' · ');
        }else paragraph(label,String(child??'—'));
      }
    };
    rows(data);
  }
}
