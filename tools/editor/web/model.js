// Source values stay frozen in the snapshot. Drafts are small and travel as
// whole records, including the revision of the file the writer actually saw.
export const scenes='dialogue/personas/scenes/';
export const isScene=path=>path.startsWith(scenes);
export const encode=JSON.stringify;
const same=(a,b)=>encode(a)===encode(b);
const copy=value=>value===undefined?undefined:JSON.parse(encode(value));

// Keep raw edits and imported drafts interchangeable on the next reload.
export function checkRecord(path,value,original){
  if(!value||typeof value!=='object'||Array.isArray(value)!==Array.isArray(original)){
    throw Error('Keep the original document type (object or array). '+path);
  }
  if(original && Object.hasOwn(original,'id') && value.id!==original.id){
    throw Error('Keep the existing record ID in '+path);
  }
  if(!original && (typeof value.id!=='string'||
      !/^dialogue\/personas\/scenes\/\d{4}-[a-z0-9]+(-[a-z0-9]+)*\.json$/.test(path)||
      path.split('/').pop().slice(5)!==value.id+'.json')){
    throw Error('A new conversation needs an ID matching its numbered file. '+path);
  }
}

export function readJSON(input){
  const value=JSON.parse(input);
  // JSON.parse alone quietly accepts duplicate keys and overflowing numbers.
  const stack=[];
  const tokens=input.matchAll(/"(?:[^"\\]|\\.)*"\s*:?|[{}\[\]]|-?\d+(?:\.\d+)?(?:[eE][+-]?\d+)?/g);
  for(const [text] of tokens){
    if(text==='{'||text==='[')stack.push(new Set());
    else if(text==='}'||text===']')stack.pop();
    else if(text.endsWith(':')){
      const key=JSON.parse(text.slice(0,-1));
      if(stack.at(-1).has(key))throw Error('Repeated key “'+key+'”');
      stack.at(-1).add(key);
    }else if(!text.startsWith('"')&&(!Number.isFinite(+text)||(Number.isInteger(+text)&&!Number.isSafeInteger(+text)))){
      throw Error('Number outside the supported range');
    }
    if(stack.length>64)throw Error('Too many nested levels');
  }
  return value;
}

export class Library{
  constructor(catalog){
    this.files=new Map(catalog.files.map(f=>[f.path,f]));
    this.edits=new Map();
    this.undo=[];
    this.redo=[];
    this.token=catalog.token;
  }
  get(path){return (this.edits.get(path)||this.files.get(path))?.value}
  paths(){return [...new Set([...this.files.keys(),...this.edits.keys()])].sort()}
  write(record){
    if(same(record.value,this.files.get(record.path)?.value))this.edits.delete(record.path);
    else this.edits.set(record.path,record);
  }
  set(path,value,group){
    const from=this.edits.get(path);
    if(same(value,this.get(path)))return;
    const to={path,base:this.files.get(path)?.base??null,value:copy(value)};
    const last=this.undo.at(-1);
    if(group && last && last.path===path && last.group===group && Date.now()-last.time<800){
      last.to=to; last.time=Date.now();
    }else{
      this.undo.push({path,from,to,group,time:Date.now()});
      if(this.undo.length>100)this.undo.shift();
    }
    this.redo=[];
    this.write(to);
  }
  step(direction){
    const move=this[direction].pop();
    if(!move)return;
    const back=direction==='undo';
    this[back?'redo':'undo'].push(move);
    move.group=null;
    this.write((back?move.from:move.to) || {path:move.path,value:this.files.get(move.path)?.value});
    return move.path;
  }
  export(){return {version:1,changes:[...this.edits.values()]}}
  import(data){
    if(data?.version!==1||!Array.isArray(data.changes)||Object.keys(data).length!==2)throw Error('Choose a Three Flames change file.');
    const seen=new Set();
    for(const entry of data.changes){
      const {path,base,value}=entry??{};
      if(typeof path!=='string'||seen.has(path)||base===undefined||Object.keys(entry).length!==3)throw Error('Invalid or repeated record.');
      seen.add(path);
      const original=this.files.get(path);
      checkRecord(path,value,original?.value);
      if(base!==(original?.base??null)&&!same(value,original?.value)){
        throw Error('Source changed since this draft was created. '+path);
      }
      if(this.edits.has(path)&&!same(value,this.get(path)))throw Error('Resolve your current draft first. '+path);
    }
    for(const {path,value} of data.changes)this.set(path,value);
    return data.changes[0]?.path;
  }
}

// Compare individual fields so that a price edit never buries the writer
// beneath the rest of the equipment table.
export function differences(before,after,where='',rows=[]){
  if(before===after)return rows;
  if(before&&after&&typeof before==='object'&&typeof after==='object'&&Array.isArray(before)===Array.isArray(after)){
    for(const name of new Set([...Object.keys(before),...Object.keys(after)])){
      const key=Array.isArray(after)?'['+(1+Number(name))+']':(where?' · ':'')+name;
      differences(Object.hasOwn(before,name)?before[name]:undefined,Object.hasOwn(after,name)?after[name]:undefined,where+key,rows);
    }
  }else rows.push({where:where||'New record',before,after});
  return rows;
}
