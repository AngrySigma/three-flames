import { $, el, btn } from './ui.js';
import { differences, readJSON, scenes, isScene } from './model.js';

const cast = {fighter:'Katryne', scholar:'Lorenzo', specialist:'Juliana', cleric:'Mogens'};
const local = lib => !!lib.token && ['127.0.0.1','localhost','[::1]'].includes(location.hostname);
const slug = title => title.normalize('NFKD').replace(/\p{M}/gu,'').toLowerCase()
  .replace(/[^a-z0-9]+/g,'-').replace(/^-|-$/g,'');
const describe = v => typeof v === 'string' && v.trim() ? v : JSON.stringify(v);

function download(patch) {
  const link = el('a');
  link.href = URL.createObjectURL(new Blob([JSON.stringify(patch)], {type:'application/json'}));
  link.download = 'three-flames-changes.json';
  link.click();
  setTimeout(() => URL.revokeObjectURL(link.href), 30000);
}

export function actions(api) {
  const modal = $('modal');
  let saving = false;
  const close = () => modal.close();
  modal.oncancel = event => { if (saving) event.preventDefault(); };

  function show(heading, ...parts) {
    const title = el('h2','',heading);
    title.id = 'modalHeading';
    const dismiss = btn('',close,'square','close');
    dismiss.setAttribute('aria-label','Close');
    modal.replaceChildren(el('div','act-head',title,dismiss), ...parts);
    if (!modal.open) modal.showModal();
    modal.scrollTop = 0;
  }

  function mode() {
    return local(api.lib())
      ? 'Save to checkout validates and writes local files, then clears this draft. Export first to share your edits.'
      : 'Browser copy. Export changes and import the file in the local editor to update the game.';
  }

  function help() {
    show('Editor guide',el('div','act-body',
      el('p','','Search the library by title, ID or text. Press / to search. Select a record to edit it or start a new conversation.'),
      el('p','','Check the live preview and try each reply. Use Ctrl Z to undo and Ctrl Shift Z to redo.'),
      el('p','','Drafts stay in this browser when storage is available. Review changes shows each edited field. Export a copy before clearing browser data or switching devices.'),
      el('p','act-note',mode())));
  }

  // Undoing a creation or discarding a new record can remove the open path.
  function changed(path) {
    api.changed();
    const lib = api.lib();
    if (path && path !== api.path() && lib.get(path) !== undefined) api.open(path);
  }

  function history(direction) {
    if (api.pending()) return api.toast('Finish editing the JSON first.');
    const path = api.lib().step(direction);
    if (path) changed(path);
  }

  function create() {
    if (api.pending()) return api.toast('Finish editing the JSON first.');
    const lib = api.lib();
    const paths = lib.paths().filter(isScene);
    const numbers = new Set(paths.map(p => Number(p.slice(scenes.length,scenes.length+4))));
    let next = Math.max(0,...numbers) + 10;
    if (next > 9999) {
      next = 1;
      while (numbers.has(next)) next++;
      if (next > 9999) return api.toast('All conversation numbers are in use.');
    }
    const title = el('input');
    title.required = true;
    title.maxLength = 100;
    title.placeholder = 'A quiet evening';
    const speaker = el('select');
    for (const [id,name] of Object.entries(cast)) speaker.add(new Option(name,id));
    const current = lib.get(api.path())?.lines;
    const visitor = Array.isArray(current) && current.find(line => Object.hasOwn(cast,line?.speaker));
    if (visitor) speaker.value = visitor.speaker;
    const submit = btn('Create conversation',null,'btn primary','plus');
    submit.type = 'submit';
    const hint = el('small','act-path');
    const form = el('form','act-body',
      el('label','','Title',title),el('label','','Participant',speaker),hint,
      el('p','act-note','Start an unfinished scene with Elsbeth. Replace both sample lines before approval.'),
      el('div','act-tools',btn('Cancel',close,'btn subtle'),submit));
    function identify() {
      const suffix = slug(title.value);
      const id = slug(cast[speaker.value]) + '-' + suffix;
      const path = scenes + String(next).padStart(4,'0') + '-' + id + '.json';
      const error = !suffix ? 'Use letters A–Z or numbers in the title.' :
        paths.some(p => lib.get(p)?.id === id || p.slice(scenes.length+5) === id+'.json') ? 'This conversation already exists. Choose another title.' : '';
      title.setCustomValidity(error);
      hint.textContent = !title.value ? '' : error || path;
      return {id,path};
    }
    form.oninput = identify;
    form.onsubmit = event => {
      event.preventDefault();
      const {id,path} = identify();
      if (!form.reportValidity()) return;
      lib.set(path,{id,status:'unfinished',type:'minor',trigger:'any',lines:[
        {speaker:'keeper',text:'Write Elsbeth’s opening line.'},
        {speaker:speaker.value,text:'Write '+cast[speaker.value]+'’s reply.'}
      ]});
      close();
      changed(path);
    };
    show('New conversation',form);
    title.focus();
  }

  async function upload() {
    const input = $('upload');
    const file = input.files[0];
    input.value = '';
    if (!file) return;
    try {
      if (file.size > 8 * 1024 * 1024) throw Error('Choose a change file up to 8 MiB.');
      const data = readJSON(new TextDecoder('utf-8',{fatal:true}).decode(await file.arrayBuffer()));
      if (api.pending() || saving || modal.open) throw Error('Finish your current action before importing.');
      const first = api.lib().import(data);
      changed(first);
      api.toast(first ? 'Changes imported.' : 'The file contains no changes.');
    } catch (error) {
      show('Import failed',el('p','act-error',error.message));
    }
  }

  function discard(path) {
    const lib = api.lib();
    if (!confirm(path ? 'Discard all edits to '+api.title(path)+'?' : 'Discard all changes in this browser draft?')) return;
    // An unrelated undo must never bring back a discarded change.
    if (path) lib.edits.delete(path);
    else lib.edits.clear();
    for (const key of ['undo','redo']) lib[key] = lib[key].filter(move => path && move.path !== path);
    changed();
    if (lib.edits.size) review();
    else close();
  }

  async function save() {
    const lib = api.lib();
    if (!local(lib) || saving || api.pending()) return;
    saving = true;
    modal.inert = true;
    const status = el('p','act-note','Checking game files and saving…');
    status.setAttribute('role','alert');
    modal.querySelector('.act-head + p').replaceWith(status);
    modal.scrollTop = 0;
    try {
      const result = await fetch('./apply',{method:'POST',mode:'same-origin',redirect:'error',
        headers:{'Content-Type':'application/json','X-Editor-Token':lib.token},
        body:JSON.stringify(lib.export())});
      const data = await result.json();
      if (!result.ok || !Array.isArray(data.files)) throw Error(data.error || 'Unexpected reply from the local editor.');
      api.applied(data);
      close();
      api.toast('Changes saved to checkout.');
    } catch (error) {
      status.className = 'act-error';
      status.textContent = error.message;
    } finally {
      saving = false;
      modal.inert = false;
    }
  }

  function review() {
    const lib = api.lib();
    const list = el('div','act-list');
    const footer = el('div','act-tools');
    const blocked = api.pending();
    let invalid = blocked;
    if (blocked) list.append(el('p','act-error','Finish editing the JSON before reviewing this draft.'));
    if (!lib.edits.size && !blocked) list.append(el('p','','Your draft has no changes.'));
    for (const {path,value} of lib.edits.values()) {
      const original = lib.files.get(path);
      const open = btn(api.title(path),() => { close(); api.open(path); },'act-link','arrow');
      const remove = btn('Discard',() => discard(path),'btn subtle','trash');
      open.disabled = remove.disabled = blocked;
      const card = el('section','act-card',el('div','act-row',open,remove),el('small','act-path',path));
      for (const message of api.errors(path)) {
        invalid = true;
        card.append(el('p','act-error',message));
      }
      // Compare a new conversation against an empty opening so its lines read separately.
      const rows = differences(original?.value ?? {lines:Array.isArray(value.lines) ? value.lines.map(() => ({})) : []},value);
      for (const {where,before,after} of rows) {
        const row = el('div','act-field',el('small','',where));
        if (before !== undefined) row.append(el('del','',describe(before)));
        if (after !== undefined) row.append(el('ins','',describe(after)));
        card.append(row);
      }
      list.append(card);
    }
    if (lib.edits.size) {
      const reset = btn('Discard all',() => discard(),'btn subtle');
      reset.disabled = blocked;
      const exportButton = btn('Export changes',() => download(lib.export()),local(lib)?'btn':'btn primary','download');
      exportButton.disabled = invalid;
      footer.append(reset,exportButton);
      if (local(lib)) {
        const write = btn('Save to checkout',save,'btn primary','check');
        write.disabled = invalid;
        footer.append(write);
      }
    } else footer.append(btn('Back to editor',close,'btn'));
    show('Review changes',el('p','act-note',mode()),list,footer);
  }

  function update() {
    const lib = api.lib();
    $('count').textContent = lib.edits.size;
    $('undo').disabled = !lib.undo.length;
    $('redo').disabled = !lib.redo.length;
  }
  $('new').onclick = create;
  $('help').onclick = help;
  $('review').onclick = review;
  $('import').onclick = () => $('upload').click();
  $('upload').onchange = upload;
  $('undo').onclick = () => history('undo');
  $('redo').onclick = () => history('redo');
  document.addEventListener('keydown',event => {
    if (event.defaultPrevented || event.isComposing || modal.open || event.altKey ||
        !(event.ctrlKey || event.metaKey) || event.key.toLowerCase() !== 'z' ||
        event.target.closest('#search, .raw')) return;
    event.preventDefault();
    history(event.shiftKey ? 'redo' : 'undo');
  });
  return {update};
}
