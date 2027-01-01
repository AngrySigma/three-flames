import { Library, isScene, readJSON, checkRecord } from './model.js';
import { $, el, btn, icon } from './ui.js';
import { navigation } from './navigation.js';
import { actions } from './actions.js';
import { renderDialogue, validateDialogue } from './dialogue.js';
import { renderReading } from './reading.js';
import { renderDungeon, validateDungeon } from './dungeon.js';
import { renderFields, previewFields, basicErrors } from './fields.js';

const first = 'dialogue/personas/scenes/0360-juliana-one-dance.json';
const storageKey = 'three-flames:editor:1:' + location.pathname;
const editor = $('editor'), preview = $('preview');
let lib, path, nav, buttons, timer, rawError = '', rawMode = false;
let stored = null, unsaved = false;

function toast(message) {
  clearTimeout(timer);
  $('toast').textContent = message;
  $('toast').hidden = false;
  timer = setTimeout(() => $('toast').hidden = true, 4300);
}

function restore() {
  try {
    stored = localStorage.getItem(storageKey);
    if (stored) lib.import(readJSON(stored));
  } catch (error) {
    if (!stored) return;
    // Keep an incompatible patch recoverable even after the next edit.
    const recovery = storageKey + ':conflict:' + Date.now();
    try { localStorage.setItem(recovery, stored); }
    catch { stored = null; } // Leave the original key untouched if storage is full.
    const link = el('a', 'btn primary', 'Download previous draft');
    link.download = 'previous-draft.json';
    link.href = URL.createObjectURL(new Blob([stored], {type:'application/json'}));
    const heading = el('h2', '', 'Previous draft kept separately');
    heading.id = 'modalHeading';
    const modal = $('modal');
    modal.replaceChildren(heading, el('p', '', error.message), link,
      btn('Continue', () => modal.close()));
    modal.showModal();
  }
}

function persist() {
  const hasDraft = lib.edits.size > 0;
  try {
    if (localStorage.getItem(storageKey) !== stored) {
      throw Error('Another tab changed this draft. Export your edits before reloading.');
    }
    const next = hasDraft ? JSON.stringify(lib.export()) : null;
    if (next) localStorage.setItem(storageKey, next);
    else localStorage.removeItem(storageKey);
    stored = next;
    unsaved = false;
    $('storage').textContent = hasDraft ? 'Draft saved in browser' :
      (lib.token ? 'Local checkout' : 'Browser drafts');
  } catch (error) {
    if (!unsaved && hasDraft) toast(error.message || 'Export your draft before leaving.');
    unsaved = hasDraft;
    $('storage').textContent = 'Browser save unavailable';
  }
}

function context(source, value) {
  return {
    path: source, value, paths: lib.paths(), get: p => lib.get(p),
    icon, open, title: api.title, match: nav.match,
    change() {
      // Consecutive typing in one field shares a history entry, never a DOM node.
      lib.set(source, value, focusGroup);
      persist();
      inspect();
      nav.mark();
    },
    refresh() {
      lib.set(source, value);
      changed();
    }
  };
}

let focusGroup = 0;
editor.addEventListener('focusin', () => focusGroup++);
const dungeon = p => p.startsWith('dungeons/');

function errors(source) {
  if (source === path && rawError) return [rawError];
  try {
    const ctx = context(source, lib.get(source));
    const issues = basicErrors(ctx);
    if (isScene(source)) issues.push(...validateDialogue(ctx));
    if (dungeon(source)) issues.push(...validateDungeon(ctx));
    return issues;
  } catch (error) {
    return ['Check the JSON structure. ' + error.message];
  }
}

function inspect(reset = false) {
  const issues = errors(path);
  const scroll = reset ? 0 : preview.scrollTop;
  preview.replaceChildren();
  if (rawError) preview.append(el('p', 'hint', 'Correct the JSON to resume preview.'));
  else {
    const render = isScene(path) ? renderReading : dungeon(path) ? renderDungeon : previewFields;
    try {
      render(preview, context(path, lib.get(path)));
    } catch (error) {
      preview.replaceChildren(el('p', 'hint', 'Preview unavailable. Check the source structure.'));
      issues.push(error.message);
    }
  }
  preview.scrollTop = scroll;
  const status = $('validation');
  status.className = issues.length ? 'invalid' : 'valid';
  status.replaceChildren(icon(issues.length ? 'error' : 'ok'),
    el('span', '', issues.length ? issues.join(' ') : 'No issues found'));
  buttons.update();
  if (rawError) $('undo').disabled = $('redo').disabled = true;
  for (const id of ['form','review','new','import']) $(id).disabled = !!rawError;
}

function editJSON() {
  const box = el('textarea', 'raw');
  box.setAttribute('aria-label', 'Source JSON');
  box.spellcheck = false;
  box.value = JSON.stringify(lib.get(path), null, 2);
  const hint = el('p', 'hint');
  const reset = btn('Restore last valid JSON', () => {
    rawError = '';
    persist();
    render();
    editor.querySelector('textarea').focus();
  });
  hint.hidden = reset.hidden = true;
  box.oninput = () => {
    try {
      const value = readJSON(box.value);
      checkRecord(path, value, lib.files.get(path)?.value);
      lib.set(path, value, focusGroup);
      rawError = '';
      persist();
      nav.mark();
    } catch (error) {
      rawError = error.message;
      $('storage').textContent = 'JSON not saved';
    }
    box.setAttribute('aria-invalid', String(!!rawError));
    hint.textContent = rawError;
    hint.hidden = reset.hidden = !rawError;
    inspect();
  };
  editor.append(hint, reset, box);
}

function render(reset = false) {
  const scroll = reset ? 0 : editor.scrollTop;
  $('title').textContent = nav.title(path);
  $('crumb').textContent = nav.crumb(path);
  $('file').textContent = path;
  $('form').setAttribute('aria-pressed', String(!rawMode));
  $('json').setAttribute('aria-pressed', String(rawMode));
  editor.replaceChildren();
  if (rawMode) editJSON();
  else {
    try {
      const form = isScene(path) ? renderDialogue : renderFields;
      form(editor, context(path, JSON.parse(JSON.stringify(lib.get(path)))));
    } catch (error) {
      editor.replaceChildren(el('p', 'hint', 'Open JSON to fix this record. ' + error.message));
    }
  }
  editor.scrollTop = scroll;
  inspect(reset);
}

function guard() {
  if (!rawError) return false;
  toast('Correct or restore the JSON before continuing.');
  editor.querySelector('.raw')?.focus();
  return true;
}

function panels(panel) {
  document.body.classList.toggle('nav-open', panel === 'nav');
  document.body.classList.toggle('preview-open', panel === 'preview');
}

function open(target) {
  if (guard()) return;
  const previous = path;
  path = lib.get(target) !== undefined ? target : lib.get(first) ? first : lib.paths()[0];
  if (!path) throw Error('The catalogue is empty.');
  if (path !== previous) rawMode = false;
  history.replaceState(null, '', '#' + path);
  panels();
  nav.render();
  render(path !== previous);
}

function changed() {
  persist();
  open(path);
}

const api = {
  lib: () => lib, path: () => path, pending: () => !!rawError, open, changed, errors,
  title: p => nav.title(p), toast,
  applied(snapshot) {
    lib = new Library(snapshot);
    changed();
  }
};

function fromHash() {
  if (rawError) {
    history.replaceState(null, '', '#' + path);
    guard();
    return;
  }
  let target;
  try { target = decodeURIComponent(location.hash.slice(1)); } catch {}
  open(target);
}

async function start() {
  for (const node of document.querySelectorAll('[data-icon]')) node.prepend(icon(node.dataset.icon));
  const result = await fetch('./catalog.json', {cache:'no-store'});
  if (!result.ok) throw Error('Catalogue request failed (' + result.status + ').');
  lib = new Library(await result.json());
  restore();
  nav = navigation(api);
  buttons = actions(api);
  for (const id of ['form', 'json']) $(id).onclick = () => {
    if (guard() || rawMode === (id === 'json')) return;
    rawMode = !rawMode;
    render(true);
  };
  $('browse').onclick = () => { panels('nav'); $('search').focus(); };
  $('showPreview').onclick = () => { panels('preview'); $('dismissPreview').focus(); };
  for (const id of ['shade', 'closeNav', 'dismissPreview']) $(id).onclick = () => panels();
  $('copyPath').onclick = async () => {
    try {
      await navigator.clipboard.writeText(path);
      toast('Source path copied');
    } catch {
      const range = document.createRange();
      range.selectNodeContents($('file'));
      const selection = getSelection();
      selection.removeAllRanges();
      selection.addRange(range);
      toast('Path selected. Use Copy to copy it.');
    }
  };
  window.addEventListener('keydown', event => {
    if (event.key === 'Escape') panels();
  }, true);
  window.addEventListener('hashchange', fromHash);
  window.addEventListener('beforeunload', event => {
    if (unsaved || rawError) { event.preventDefault(); event.returnValue = true; }
  });
  persist();
  fromHash();
}

start().catch(error => {
  $('storage').textContent = 'Unavailable';
  $('title').textContent = 'Could not open library';
  editor.textContent = error.message;
  console.error(error);
});
