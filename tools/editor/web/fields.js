import {el,pretty,icon,btn} from './ui.js';

const labelFor=(key,i)=>Array.isArray(key)?'Entry '+(Number(i)+1):pretty(i);
function shortLabel(record,index){
  const name=record?.name||record?.trait||record?.id||record?.kind||record?.title||record?.speaker;
  return typeof name==='string'?pretty(name):'Entry '+(index+1);
}

// The form walks source fields, never resolving or rewriting pack directives.
export function renderFields(host,ctx){
  function populate(parent,root,depth=0){
    for(const [key,value] of Object.entries(root)){
      const label=labelFor(root,key);
      if(value!==null&&typeof value==='object'){
        const many=Object.keys(value).length;
        const row=el('details','folder');
        const title=Array.isArray(root)?shortLabel(value,Number(key)):label;
        row.append(el('summary','',icon('next'),el('strong','',title),el('small','',String(many))));
        const group=el('div','children');
        row.append(group);
        const load=()=>{if(!group.childElementCount)populate(group,value,depth+1)};
        row.ontoggle=()=>{if(row.open)load()};
        if((Array.isArray(root)?key==='0':Object.keys(root).length<=6&&depth<1&&many<=8)||ctx.match?.(value)){
          row.open=true;load();
        }
        parent.append(row);
        continue;
      }
      const field=el('label','field',el('span','',label));
      const string=typeof value==='string';
      const long=string&&(value.length>40||value.includes('\n')||/^(report|text|speech|reply|context|cue|opening|request|decline|welcome)$/.test(key));
      const input=el(long?'textarea':'input');
      input.setAttribute('aria-label',label);
      if(typeof value==='boolean'){
        input.type='checkbox';input.checked=value;
      }else{
        if(typeof value==='number'){input.type='number';input.step='any'}
        input.value=value===null?'null':value;
        input.readOnly=value===null||key.startsWith('$')||key==='id';
        if(long){input.rows=Math.min(9,Math.max(2,Math.ceil(value.length/52)));field.classList.add('long')}
      }
      input.oninput=()=>{
        if(input.type==='number'&&!Number.isFinite(input.valueAsNumber)){
          input.setCustomValidity('Enter a number.');return;
        }
        input.setCustomValidity('');
        root[key]=input.type==='checkbox'?input.checked:input.type==='number'?input.valueAsNumber:input.value;
        ctx.change();
      };
      input.onblur=()=>{if(!input.validity.valid){input.value=root[key];input.setCustomValidity('')}};
      field.append(input);
      if(Array.isArray(root)&&string&&root.length>1){
        const remove=btn('',()=>{root.splice(+key,1);ctx.refresh()},'square','trash');
        remove.title='Remove entry';remove.setAttribute('aria-label',remove.title);
        field.append(remove);
      }
      parent.append(field);
    }
    if(Array.isArray(root)&&root.length&&root.every(x=>typeof x==='string')){
      parent.append(btn('Add entry',()=>{root.push('');ctx.refresh()},'btn inline','plus'));
    }
  }
  const wrap=el('div','fields');
  populate(wrap,ctx.value);
  host.append(wrap);
}
export function basicErrors(ctx){
  const {path,value}=ctx;
  const errors=[];
  if(!value||typeof value!=='object')return ['The document must be an object or array.'];
  function walk(v,trail){
    if(v&&typeof v==='object'){
      if(Array.isArray(v)){
        const ids=v.map(x=>x?.id).filter(x=>typeof x==='string');
        if(new Set(ids).size<ids.length)errors.push('Duplicate ID in '+(trail||'this list')+'.');
      }
      for(const [k,item] of Object.entries(v))walk(item,trail?trail+' · '+k:k);
    }else if(typeof v==='number'&&!Number.isFinite(v))errors.push('Invalid number in '+trail);
  }
  walk(value,'');
  if(path==='balance/economy.json'){
    for(const key of ['starting_sechser','work_sechser','starting_beds','max_treatment_days','commission_watches']){
      if(!Number.isInteger(value[key])||value[key]<1)errors.push(pretty(key)+' must be a positive integer.');
    }
    if(!Array.isArray(value.discounts)||value.discounts.some((d,i,all)=>!Number.isInteger(d?.points)||!Number.isInteger(d?.percent)||d.percent>=100||d.percent<=(all[i-1]?.percent??0)||d.points<=(all[i-1]?.points??0)))errors.push('Discounts need increasing points and percentages below 100.');
  }
  if(path==='characters/recruitment.json'){
    for(const [id,n] of Object.entries(value.target_chances||{}))if(!Number.isInteger(n)||n<1||n>5)errors.push(id+' must have 1–5 chances in six.');
  }
  if(path.startsWith('dialogue/')&&!path.includes('/scenes/')&&Object.values(value).some(v=>typeof v==='string'&&!v.trim()))errors.push('Complete the empty fields.');
  if(path.startsWith('journal/')&&Object.values(value).some(pool=>!Array.isArray(pool)||!pool.length||new Set(pool).size!==pool.length||pool.some(t=>typeof t!=='string'||!t.trim()||/[\r\n]/.test(t))))errors.push('Each journal action needs distinct, nonempty lines.');
  return errors;
}

export function previewFields(host,ctx){
  const data=ctx.value;
  const prose=el('div','prose');
  host.append(prose);
  const paragraph=(name,text)=>{
    if(typeof text==='string'&&text)prose.append(el('p','',el('strong','',name),text));
  };
  if(ctx.path.startsWith('dialogue/')){
    if(Array.isArray(data.lines))for(const line of data.lines)paragraph('',line);
    else if(Array.isArray(data.exchanges)){
      for(const item of data.exchanges){
        paragraph(data.title,item.speech);paragraph('Elsbeth',item.reply);
      }
      paragraph(data.title,data.closing);
    }else{
      paragraph(data.name,data.opening);paragraph('Elsbeth',data.question);paragraph(data.name,data.request);
      paragraph('Accept',data.welcome);paragraph('Decline',data.decline);paragraph('',data.terms);
    }
  }else if(ctx.path.startsWith('journal/')){
    for(const [action,lines] of Object.entries(data)){
      if(Array.isArray(lines))paragraph(pretty(action),lines.map(s=>String(s).replace(/\[name\]/gi,'Juliana')).join('\n'));
    }
  }else if(Array.isArray(data)&&ctx.path.startsWith('equipment/')){
    for(const item of data)paragraph(item.name,'City '+(item.city_price_kreuzer??'—')+' kr · Rural '+(item.rural_price_kreuzer??'—')+' kr');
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
