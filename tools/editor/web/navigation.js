import { $, el, btn, icon, pretty } from './ui.js';
import { isScene } from './model.js';

const categories = new Map([
  ['dialogue','Dialogues'], ['dungeons','Dungeons'], ['equipment','Equipment'],
  ['balance','Balance'], ['characters','Characters'], ['classes','Classes'],
  ['encounters','Encounters'], ['journal','Journal'], ['monsters','Monsters'],
  ['region','Regional roads'], ['spells','Spells'], ['town','Town'], ['traits','Traits'], ['world','World']
]);
const cast = new Map([
  ['specialist','Juliana Schlosser'], ['fighter','Katryne Blome'],
  ['scholar','Lorenzo Fasoli'], ['cleric','Mogens Pedersen']
]);
const name = s => typeof s === 'string' && s.trim();
const clean = s => pretty(s.replace(/^(rf|ktt|bs)-/, '').replace(/-stage$/, ''));
const fold = s => s.toLowerCase().replace(/’/g,"'").normalize('NFD').replace(/\p{M}/gu,'');
const categoryName = key => categories.get(key) || pretty(key);

function describe(lib, path) {
  const [category,...dirs] = path.split('/');
  const stem = dirs.pop().replace(/\.json$/, '').replace(/^\d{3,4}-/, '');
  const value = lib.get(path);
  const groups = [];
  let portrait;
  let label = name(value?.title) || name(value?.name) || clean(stem);
  if (isScene(path)) {
    const lines = Array.isArray(value?.lines) ? value.lines : [];
    const role = lines.find(line => cast.has(line?.speaker))?.speaker;
    if (value?.type === 'pair') groups.push('Pairs');
    else if (role) {
      portrait = role;
      groups.push(name(lib.get('dialogue/introductions/'+role+'.json')?.name) || cast.get(role));
    } else groups.push('Conversations');
    label = pretty(stem.replace(/^(katryne|juliana|lorenzo|mogens|pair)-/, '') || stem);
  } else if (category === 'dialogue') {
    if (dirs[0] === 'opening') groups.push('Opening scenes');
    else if (dirs[0] === 'introductions') groups.push('Introductions');
    else label = 'Conversation index';
  } else if (category === 'dungeons') {
    const site = dirs.shift();
    groups.push(site ? name(lib.get('dungeons/'+site+'/pack.json')?.name) || pretty(site) : 'Thuins Old Quarry');
    if (!dirs.length) groups.push('Overview');
    else {
      groups.push(...dirs.map(clean));
      if (dirs[0] === 'triggers' && name(value?.id)) label = clean(value.id);
      if (/^\d{3}-\d{3}$/.test(stem)) label = 'Rolls '+stem.replace('-', '–');
    }
    if (stem === 'pack') label = 'Site settings';
    if (!site && stem.endsWith('-wandering')) label = 'Wandering encounters';
  } else if (category === 'region' || category === 'equipment') {
    groups.push(...dirs.slice(1).map(pretty));
    if (stem === 'pack') label = category === 'equipment' ? 'Equipment index' : 'Road index';
    if (category === 'equipment' && Array.isArray(value) && name(value[0]?.name) && name(value.at(-1)?.name))
      label = value[0].name+' – '+value.at(-1).name;
  } else groups.push(...dirs.map(pretty));
  const crumb = [categoryName(category), ...groups].join('  /  ');
  return {path, category, groups, portrait, label, crumb};
}

// Library replaces records on edit. Reuse the text of unchanged records while typing.
const index = new WeakMap();
function searchable(value) {
  if (!value || typeof value !== 'object') return {text:String(value), folded:fold(String(value))};
  if (!index.has(value)) {
    const parts = [];
    function collect(node) {
      if (Array.isArray(node)) node.forEach(collect);
      else if (node && typeof node === 'object') {
        for (const [key,child] of Object.entries(node)) {
          parts.push(key);
          collect(child);
        }
      } else parts.push(String(node));
    }
    collect(value);
    const text = parts.join('\n');
    index.set(value, {text,folded:fold(text)});
  }
  return index.get(value);
}

export function navigation(api) {
  const category = $('category'), search = $('search'), list = $('list');
  const expanded = new Set();
  const pageSize = 60;
  let lastPath, limit = pageSize, query = '', items = new Map();
  const info = path => describe(api.lib(), path);
  const match = value => Boolean(query) && searchable(value).folded.includes(query);

  function mark() {
    const edits = api.lib().edits;
    for (const [path, button] of items) {
      const changed = edits.has(path);
      if (button.classList.contains('nav-edited') === changed && button.title) continue;
      button.classList.toggle('nav-edited',changed);
      button.title = (changed ? 'Edited · ' : '') + path;
    }
    for (const group of list.querySelectorAll('details'))
      group.firstChild.classList.toggle('nav-edited', !!group.querySelector('.nav-file.nav-edited'));
  }

  function entry(row) {
    const button = btn(el('span','nav-label',row.label), () => api.open(row.path), 'nav-file');
    if (row.path === api.path()) button.setAttribute('aria-current','page');
    items.set(row.path,button);
    return button;
  }

  function folder(row, label, id) {
    const group = el('details','nav-folder');
    const summary = el('summary','',icon('next'));
    if (row.portrait) {
      const img = el('img');
      img.alt = '';
      img.src = './assets/'+row.portrait+'.png';
      summary.append(el('span','nav-face',img));
    }
    const count = el('small');
    summary.append(el('span','nav-label',label), count);
    group.append(summary);
    group.open = expanded.has(id);
    group.ontoggle = () => {
      if (!group.isConnected) return;
      if (group.open) expanded.add(id);
      else expanded.delete(id);
    };
    return {group, count, size:0};
  }

  function tree(rows, root) {
    const folders = new Map();
    for (const row of rows) {
      let parent = root, key = row.category;
      for (const label of row.groups) {
        key += '/'+label;
        if (!folders.has(key)) {
          const node = folder(row,label,key);
          folders.set(key,node);
          parent.append(node.group);
        }
        const node = folders.get(key);
        if (row.path === api.path()) {
          expanded.add(key);
          node.group.open = true;
        }
        node.count.textContent = ++node.size;
        parent = node.group;
      }
      parent.append(entry(row));
    }
  }

  function hit(row) {
    const meta = fold(row.label+' '+row.crumb+' '+row.path);
    const {text,folded} = searchable(api.lib().get(row.path));
    const at = folded.indexOf(query);
    if (meta.includes(query) || at >= 0)
      return {row,text,at,rank:fold(row.label) === query ? 0 : meta.includes(query) ? 1 : 2};
  }

  function results(rows, root) {
    const found = rows.map(hit).filter(Boolean);
    found.sort((a,b) => a.rank-b.rank);
    const status = el('p','nav-status',found.length ? found.length+' result'+(found.length===1?'':'s')+' across all content' : 'No matches. Try a name, ID or phrase.');
    status.setAttribute('role','status');
    root.append(status);
    const current = found.findIndex(hit => hit.row.path === api.path());
    if (current >= limit && lastPath !== api.path()) limit = current+1;
    for (const {row,text,at} of found.slice(0,limit)) {
      const button = entry(row);
      button.classList.add('nav-hit');
      button.append(el('small','',row.crumb));
      if (at >= 0) {
        const line = text.lastIndexOf('\n',at)+1, end = at+query.length;
        const next = text.indexOf('\n',end);
        const start = Math.max(line,at-28), stop = next < 0 ? text.length : next;
        button.append(el('span','nav-excerpt',(start>line?'…':'')+text.slice(start,at),
          el('mark','',text.slice(at,end)), text.slice(end,Math.min(end+40,stop))+(end+40 < stop?'…':'')));
      }
      root.append(button);
    }
    if (found.length > limit) root.append(btn('Show more',() => {
      const next = found[limit].row.path;
      limit += pageSize;
      render();
      items.get(next)?.focus();
    },'nav-more'));
  }

  function render() {
    const lib = api.lib(), path = api.path();
    const moved = lastPath !== path;
    const paths = lib.paths();
    const keys = new Set(paths.map(p => p.split('/')[0]));
    if (category.options.length !== keys.size) {
      const order = [...categories.keys()].filter(k => keys.delete(k));
      category.replaceChildren(...[...order,...keys].map(k => new Option(categoryName(k),k)));
    }
    if (moved && path) {
      category.value = path.split('/')[0];
      if (query && !hit(info(path))) search.value = '';
    }
    const previous = query;
    query = fold(search.value.trim());
    if (previous !== query) limit = pageSize;
    const root = document.createDocumentFragment();
    const focus = list.contains(document.activeElement);
    const rows = paths.filter(p => query || p.startsWith(category.value+'/')).map(info);
    items = new Map();
    if (query) results(rows,root);
    else {
      // Keep speakers in authored order, followed by openings and supporting records.
      if (category.value === 'dialogue') rows.sort((a,b) => Number(isScene(b.path))-Number(isScene(a.path)));
      tree(rows,root);
    }
    list.replaceChildren(root);
    lastPath = path;
    mark();
    const current = items.get(path);
    if (focus && current) current.focus({preventScroll:true});
    if (previous !== query) list.scrollTop = 0;
    if (!query || moved) reveal(current);
  }

  function reveal(current) {
    if (current && list.clientHeight) {
      const y = current.getBoundingClientRect(), box = list.getBoundingClientRect();
      if (y.bottom > box.bottom || y.top < box.top) list.scrollTop += y.top-box.top-list.clientHeight*0.68;
    }
  }

  $('browse')?.addEventListener('click', () => requestAnimationFrame(() => reveal(items.get(api.path()))));
  category.onchange = () => {
    search.value = '';
    list.scrollTop = 0;
    render();
  };
  search.oninput = render;
  search.onkeydown = event => {
    if (event.isComposing) return;
    if (event.key === 'Enter' || event.key === 'ArrowDown') {
      event.preventDefault();
      const first = list.querySelector('.nav-file');
      if (event.key === 'Enter') first?.click();
      else first?.focus();
    }
  };
  document.addEventListener('keydown', event => {
    if (event.key !== '/' || event.ctrlKey || event.metaKey || event.altKey || event.defaultPrevented ||
        event.target.closest('input,textarea,select,[contenteditable]') || $('modal')?.open) return;
    event.preventDefault();
    if ($('browse')?.offsetWidth && !document.body.classList.contains('nav-open')) $('browse').click();
    search.focus();
    search.select();
  });
  return {render,mark,match,title:path=>info(path).label,crumb:path=>info(path).crumb};
}
