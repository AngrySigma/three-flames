// SVG line icons share the surrounding text colour.
const paths = {
  plus:'M12 5v14M5 12h14', minus:'M5 12h14', up:'m6 15 6-6 6 6', down:'m6 9 6 6 6-6',
  trash:'M3 6h18M6 6l1 15h10l1-15M9 6V3h6v3m-5 4v7m4-7v7',
  copy:'M9 9h11v12H9zM5 16H3V3h12v2', play:'M6 4v16l13-8z', back:'m15 6-6 6 6 6',
  next:'m9 6 6 6-6 6', check:'m4 12 5 5L20 6', close:'M6 6l12 12M6 18 18 6',
  book:'M12 6Q8 3 2 5v14q5-2 10 1 5-3 10-1V5q-5-2-10 1v14', arrow:'M4 12h16m-6-6 6 6-6 6',
  reset:'M4 4v6h6M4 10a8 8 0 1 1 1 7', pencil:'M4 16 16.5 3.5a3 3 0 0 1 4 4L8 20l-5 1zM14 6l4 4',
  more:'M5 12h.2M12 12h.2M19 12h.2', menu:'M3 5h18M3 12h18M3 19h18',
  undo:'M9 5 3 11l6 6M4 11h10q6 0 6 7', redo:'m15 5 6 6-6 6m5-6H10q-6 0-6 7',
  upload:'M4 15v5h16v-5M12 3v12M6 9l6-6 6 6', download:'M4 16v5h16v-5M12 3v12M6 9l6 6 6-6',
  search:'M18 10a7.5 7.5 0 1 1-15 0 7.5 7.5 0 0 1 15 0ZM16 16l5 5',
  file:'M5 2h9l5 5v15H5zM14 2v6h5M9 12h6M9 16h6',
  eye:'M2 12Q12-3 22 12 12 27 2 12Zm13 0a3 3 0 1 0-6 0 3 3 0 1 0 6 0',
  help:'M22 12a10 10 0 1 1-20 0 10 10 0 0 1 20 0Zm-13-3a3 3 0 1 1 5 2q-2 1-2 3m0 3v.2',
  code:'m7 6-6 6 6 6m10-12 6 6-6 6M14 4l-4 16',
  error:'M12 4 2 21h20ZM12 10v4m0 3v.2',
  bubble:'M4 4h16v13H9l-5 4zM8 9h8M8 12h5',
  ok:'M22 12a10 10 0 1 1-20 0 10 10 0 0 1 20 0Zm-15 0 3 3 7-7'
};
export function icon(name){
  const node=document.createElementNS('http://www.w3.org/2000/svg','svg');
  node.setAttribute('viewBox','0 0 24 24');
  node.setAttribute('aria-hidden','true');
  const path=document.createElementNS(node.namespaceURI,'path');
  path.setAttribute('d',paths[name==='chevron'?'down':name]||paths.file);
  for(const [k,v] of Object.entries({stroke:'currentColor',fill:'none','stroke-width':name==='more'?3:1.75,'stroke-linecap':'round','stroke-linejoin':'round'}))path.setAttribute(k,v);
  node.append(path);
  return node;
}
export function el(tag,cls='',...children){
  const e=document.createElement(tag);
  if(cls)e.className=cls;
  e.append(...children);
  return e;
}
export function btn(label,run,cls='btn',glyph){
  const b=el('button',cls,label);
  b.type='button';
  if(glyph)b.prepend(icon(glyph));
  b.onclick=run;
  return b;
}
export function pretty(s){
  const str=String(s).replace(/([a-z])([A-Z])/g,'$1 $2').replace(/[-_]+/g,' ').trim();
  return str.charAt(0).toUpperCase()+str.slice(1);
}
export const $=id=>document.getElementById(id);
