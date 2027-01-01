import { pretty } from './ui.js';

const list = value => Array.isArray(value) ? value.filter(v => v != null) : [];
const join = (...parts) => parts.filter(Boolean).join(' · ');
const quarry = 'dungeons/thuins-old-quarry';

// Keep IDs local to one pack. Nested options are scoped to a single stage.
function site(ctx) {
  const root = ctx.path.split('/').slice(0, 2).join('/') + '/';
  const records = [], ids = new Map(), duplicates = new Set();
  function add(type, row, path, parent) {
    const item = { type, row, path, parent, children: [] };
    records.push(item);
    if (parent) parent.children.push(item);
    if (row.id && type !== 'option') {
      if (ids.has(row.id)) duplicates.add(row.id);
      ids.set(row.id, item);
    }
    return item;
  }
  for (const path of ctx.paths) {
    if (!path.startsWith(root)) continue;
    const parts = path.slice(root.length).split('/');
    const key = parts[0].replace(/\.json$/, '');
    const type = key === 'visit_flags' ? 'flags' : parts.length > 2
      ? (key === 'stages' ? 'option' : 'result') : key;
    const value = path === ctx.path ? ctx.value : ctx.get(path);
    for (const row of list(Array.isArray(value) ? value : [value])) {
      add(type, type === 'flags' ? {id: row} : row, path);
    }
  }
  const of = type => records.filter(item => item.type === type);
  for (const item of [...of('stages'), ...of('wandering')]) {
    const stage = item.type === 'stages';
    const rows = stage ? item.row.options : item.row.results;
    const type = stage ? 'option' : 'result';
    if (Array.isArray(rows)) {
      for (const row of list(rows)) add(type, row, item.path, item);
    } else {
      const pattern = stage ? rows?.$list : rows?.$concat;
      for (const child of of(type)) {
        const path = child.path.slice(0, child.path.lastIndexOf('/') + 1);
        if (path + '*.json' !== root + item.type + '/' + pattern) continue;
        child.parent = item;
        item.children.push(child);
      }
    }
  }
  for (const item of records) {
    const {row, path} = item;
    if (row.cue?.id) add('cues', row.cue, path, item);
  }
  return {of, ids, duplicates, current: records.filter(r => r.path === ctx.path)};
}

const effects = new Map([
  ['flags', ['set-flag','clear-flag']],
  ['pickups', ['expose','take','restore','bind','remove','consume','place-loose','move-item','deliver-load']],
  ['edges', ['avoid-passage']], ['cues', ['witness']], ['rooms', ['leave-observer']]
].flatMap(([type, kinds]) => kinds.map(kind => [kind, type])));
const outcomes = row => [[row.check ? 'Success' : 'Result', row.result],
  ['Failure', row.failure], ['Natural six', row.on_natural_six]].filter(([, outcome]) => outcome);

function references({type, row}) {
  const refs = [];
  const ref = (target, id, label) => refs.push({target, id, label});
  if (type === 'pack') ref('rooms', row.approach?.to, 'Entrance');
  if (type === 'edges') {
    ref('rooms', row.from, 'From');
    ref('rooms', row.to, 'To');
    if (row.inward_flag != null) ref('flags', row.inward_flag, 'Inward');
    if (row.outward_flag != null) ref('flags', row.outward_flag, 'Outward');
  }
  if (type === 'rooms' && row.wandering != null) ref('wandering', row.wandering, 'Wandering');
  if (type === 'pickups' || type === 'objectives') ref('rooms', row.room, 'Room');
  if (type === 'objectives') ref('cues', row.cue, 'Cue');
  if (row.clears != null) ref('cues', row.clears, 'Clears');
  if (type === 'triggers') ref(row.activation === 'approach' ? 'edges' : 'rooms', row.location, 'Location');
  if (type === 'triggers' || row.stage != null) ref('stages', row.stage, 'Stage');
  if (row.contact?.dark_stage != null) ref('stages', row.contact.dark_stage, 'In darkness');
  for (const [reaction, id] of Object.entries(row.contact?.reactions ?? {})) ref('stages', id, pretty(reaction));
  if (row.fallback != null) ref('result', row.fallback, 'Fallback');
  const req = row.requires;
  for (const id of list(req?.set)) ref('flags', id, 'Needs');
  for (const id of list(req?.clear)) ref('flags', id, 'Unless');
  if (req?.at_room != null) ref('rooms', req.at_room, 'Only at');
  if (req?.known_cue != null) ref('cues', req.known_cue, 'Known');
  if (req?.local_object != null) ref('pickups', req.local_object, 'Present');
  if (row.check?.kind === 'combat') ref('opponents', row.check.subject, 'Fight');
  for (const [, outcome] of outcomes(row)) {
    if (outcome.next != null) ref('stages', outcome.next, 'Next');
    for (const effect of list(outcome.effects)) {
      const target = effects.get(effect.kind);
      if (target) ref(target, effect.id, pretty(effect.kind));
      if (['move-item','deliver-load'].includes(effect.kind)) ref('rooms', effect.value, 'Destination');
      if (effect.kind === 'stage-decoy') ref('edges', effect.value, 'Passage');
    }
  }
  return refs;
}

export function validateDungeon(ctx) {
  const errors = [];
  function weight(row, value = row.weight) {
    if (!Number.isInteger(value) || value < 1 || value > 10000)
      errors.push((row.id || 'Entry') + ' needs a weight from 1 to 10,000.');
  }
  if (ctx.path === quarry + '-wandering.json') {
    const {faces, trigger} = ctx.value?.gate ?? {};
    if (!Number.isInteger(faces) || faces < 1 || faces > 20 ||
        !Number.isInteger(trigger) || trigger < 1 || trigger > faces)
      errors.push('Use 1–20 faces and a trigger between 1 and the number of faces.');
    for (const row of list(ctx.value?.results)) {
      weight(row);
      for (const response of list(row.responses)) weight(response);
    }
    return errors;
  }
  const {current, ids, duplicates} = site(ctx);
  for (const item of current) {
    const {row, type, parent, children} = item;
    if (!row.id) errors.push('Missing ID in ' + type + '.');
    else if (type === 'option' ? parent?.children.some(c => c !== item && c.row.id === row.id)
                              : duplicates.has(row.id)) errors.push('Duplicate ID ' + row.id + '.');
    if (['rooms', 'edges', 'triggers', 'result'].includes(type) && !row.cue?.id)
      errors.push(row.id + ' needs a cue ID.');
    if (type === 'option' || type === 'result') weight(row);
    if (type === 'triggers') weight(row, row.weight ?? 4);
    if (type === 'stages' && !children.length) errors.push(row.id + ' needs at least one option.');
    if (type === 'wandering' && !children.length) errors.push(row.id + ' needs at least one result.');
    if (type === 'option') {
      if (!Number.isInteger(row.turns) || row.turns < 0 || row.turns > 6)
        errors.push(row.id + ' needs a duration of 0–6 turns.');
      if (!row.result || (row.check && !row.failure)) errors.push(row.id + ' is missing an outcome.');
    }
    for (const {target, id, label} of references(item)) {
      const found = ids.get(id);
      if (found?.type !== target || (target === 'result' && found.parent !== parent))
        errors.push((row.id || type) + ' · ' + label + ' cannot find “' + (id || 'empty') + '” in ' + target + '.');
    }
  }
  return [...new Set(errors)];
}

function equipment(kits) {
  return list(kits).map(kit => list(kit.all_of).map(need =>
    (need.consume ? 'use up ' : '') + (need.count > 1 ? need.count + ' × ' : '') +
    list(need.any_of).map(pretty).join(' or ') + (need.packed_only ? ' (packed)' : '')
  ).join(' + ')).join(' / ');
}

export function renderDungeon(host, ctx) {
  const {current, ids, of} = site(ctx);
  function node(parent, tag, cls, text) {
    const el = document.createElement(tag);
    el.className = 'dg-' + cls;
    if (text != null) el.textContent = text;
    parent.append(el);
    return el;
  }
  const root = node(host, 'div', 'preview');
  const label = text => node(root, 'h4', 'label', text);
  const title = text => node(root, 'h3', 'title', text);
  const note = text => text && node(root, 'div', 'note', text);
  const prose = text => text && node(root, 'p', 'prose', text);
  const name = row => row?.name || pretty(row?.id || 'Untitled');
  function cue(row) {
    prose(row?.text);
    if (row?.dark_text) node(root, 'p', 'dark', row.dark_text);
  }
  function link(path, text, detail) {
    const active = path && path !== ctx.path;
    const line = node(root, active ? 'button' : 'div', 'link');
    const body = node(line, 'span', 'body', text);
    if (detail) node(body, 'small', 'detail', detail);
    if (active) {
      line.type = 'button';
      line.title = path;
      line.onclick = () => ctx.open(path);
      line.append(ctx.icon('next'));
    }
  }
  function related({target, id, label}) {
    const item = ids.get(id);
    if (item?.type !== target) return note('Missing ' + label.toLowerCase() + ' · ' + (id || 'empty'));
    const row = item.row;
    const detail = target === 'opponents' ? stats(row) : target === 'cues' ? row.text : '';
    link(item.path, label + ' · ' + name(row), detail);
  }
  function stats(r) {
    return join((r.count ?? 1) + ' × ' + r.hit_dice + ' HD', r.stamina + ' stamina',
      r.wounds + ' wounds', 'd' + r.damage_die + ' damage', 'morale ' + r.morale);
  }
  function conditions(row) {
    const req = row.requires;
    note(join(row.requires_light || (row.activation && row.requires_light == null) ? 'Needs light' : '',
      row.dark_only && 'Dark only', row.repeatable && 'Repeatable', row.purpose && pretty(row.purpose),
      row.spell, req?.watch && pretty(req.watch), req?.character_class,
      req?.min_mobile && req.min_mobile + ' mobile', equipment(req?.equipment)));
    if (req?.item) link(ids.get(req.item)?.path, 'Requires · ' + name(ids.get(req.item)?.row ?? {id:req.item}));
    if (row.quick_with) note('Quick with ' + equipment(row.quick_with));
  }
  function option(item) {
    const {row, path} = item;
    const check = row.check;
    label(join('Weight ' + row.weight, row.turns + (row.turns === 1 ? ' turn' : ' turns')));
    if (path === ctx.path) title(name(row));
    else link(path, name(row));
    conditions(row);
    if (check) note(join(pretty(check.kind) + ' check', check.chance && check.chance + ' in 6',
      check.modifier && (check.modifier > 0 ? '+' : '') + check.modifier, check.noisy === false && 'Quiet'));
    references({row: {requires:row.requires, check}}).forEach(related);
    for (const [heading, outcome] of outcomes(row)) {
      node(root, 'strong', 'outcome', heading);
      for (const effect of list(outcome.effects)) {
        const {kind, id, value, damage} = effect;
        if (kind === 'report') prose(value);
        else if (effects.has(kind)) related({target:effects.get(kind), id, label:pretty(kind)});
        else note(join(pretty(kind), damage && damage.dice + 'd' + damage.faces +
          (damage.direct_wounds ? ' wounds' : ''), value || id));
        if (kind === 'move-item' || kind === 'deliver-load') related({target:'rooms', id:value, label:'Destination'});
        if (kind === 'stage-decoy') related({target:'edges', id:value, label:'Passage'});
      }
      if (outcome.next) related({target:'stages', id:outcome.next, label:'Next'});
      else if (!list(outcome.effects).length) note('End encounter');
    }
  }
  function encounters(id) {
    const triggers = of('triggers').filter(t => t.row.location === id);
    if (triggers.length) label('Encounters');
    for (const {path, row} of triggers)
      link(path, join(pretty(row.activation), 'weight ' + (row.weight ?? 4)), row.cue?.text || row.id);
  }
  function room(row) {
    title(row.name);
    cue(row.cue);
    const ways = of('edges').filter(({row:e}) => e.from === row.id || (!e.one_way && e.to === row.id));
    label('Exits · ' + ways.length);
    for (const {row:e, path} of ways) {
      const forward = e.from === row.id;
      const dest = forward ? e.to : e.from;
      const gate = forward ? e.inward_flag : e.outward_flag;
      const room = ids.get(dest);
      link(room?.path, join(room?.row.name || dest, e.feet + ' ft'),
        join(e.one_way && 'One way', e.concealed && 'Concealed', gate && 'Needs ' + pretty(gate), e.access));
      link(path, 'Passage · ' + e.id, e.cue?.text);
      encounters(e.id);
    }
    encounters(row.id);
    const finds = [...of('pickups'), ...of('objectives')].filter(f => f.row.room === row.id);
    if (finds.length) label('Finds & objectives');
    for (const {row:r, path} of finds) link(path, name(r), loot(r));
    if (row.wandering) label('On the watch');
    references({type:'rooms', row}).forEach(related);
    for (const section of [...list(row.sections), ...list(row.surface)]) {
      label(section.name || 'Surface');
      prose(section.cue);
      note(join(section.check, section.tool, section.spell));
      note(section.success);
      note(section.failure);
    }
  }
  function loot(r) {
    return join(r.silver != null && r.silver + ' silver', r.kind, r.load, r.hidden && 'Hidden');
  }
  function quarryPreview() {
    const row = ctx.value ?? {};
    if (ctx.path === quarry + '-wandering.json') {
      title('Wandering encounters');
      note('Roll ' + (row.gate?.trigger ?? '?') + ' on d' + (row.gate?.faces ?? '?') + ' to draw. Ineligible results use up the draw.');
      link(quarry + '.json', 'Thuins Old Quarry');
      for (const result of list(row.results)) {
        label(join(pretty(result.outcome), 'weight ' + result.weight));
        note(join(pretty(result.selector), result.limit_per_delve && result.limit_per_delve + ' per delve'));
        prose(result.sight);
        if (result.sound) note('Sound · ' + result.sound);
        for (const r of list(result.responses)) {
          note(join(pretty(r.id), 'weight ' + r.weight, r.requires_light && 'Needs light'));
          prose(r.sight_suffix || r.sound_suffix);
        }
      }
    } else {
      title(row.name);
      link(quarry + '-wandering.json', 'Wandering encounters');
      const rooms = [row.mouth, row.fork, row.bay, row.recess];
      const place = id => rooms.find(r => r?.id === id)?.name || id;
      for (const e of list(row.passages)) {
        label(place(e.from) + ' ↔ ' + place(e.to));
        note(e.unmapped_feet + ' ft · ' + e.mapped_feet + ' ft mapped');
      }
      for (const r of list(row.rumours)) prose(r.text);
    }
  }

  if (ctx.path.startsWith(quarry)) return quarryPreview();
  const top = current.filter(item => item.parent?.path !== ctx.path);
  if (!top.length) note('No entries yet.');
  if (top[0]?.parent) link(top[0].parent.path, name(top[0].parent.row));
  for (const item of top) {
    const {type, row, children, path} = item;
    if (type === 'rooms') { room(row); continue; }
    if (type === 'option') { option(item); continue; }
    if (top.length > 1) label(name(row));
    else title(name(row));
    if (type === 'pack') {
      note(join(of('rooms').length + ' rooms', of('edges').length + ' passages', of('triggers').length + ' encounters'));
      note(row.approach?.outward_watches + ' watches out · ' + row.approach?.homeward_watches + ' home');
      references(item).forEach(related);
      label('Rooms');
      for (const room of of('rooms')) link(room.path, name(room.row));
      continue;
    }
    if (type === 'stages') {
      for (const trigger of of('triggers').filter(t => t.row.stage === row.id))
        link(trigger.path, name(trigger.row), trigger.row.cue?.text);
      for (const inspection of list(row.inspections)) note('Inspect · ' + inspection.name);
      children.forEach(option);
      continue;
    }
    if (type === 'wandering') {
      const paths = new Set(children.map(c => c.path));
      if (!paths.has(path)) {
        for (const file of paths) link(file, ctx.title(file));
        continue;
      }
    }
    if (type === 'edges') note(join(row.feet + ' ft', row.one_way ? 'One way' : 'Both ways',
      row.concealed && 'Concealed', row.access, row.freight && 'Freight · ' + row.freight));
    if (type === 'pickups') note(loot(row));
    if (type === 'opponents' || type === 'pickups') {
      for (const action of of('option')) {
        if (action.row.requires?.item === row.id || references(action).some(ref => ref.id === row.id))
          link(action.path, 'Action · ' + name(action.row));
      }
    }
    if (type === 'opponents') {
      note(stats(row));
      note(join('Defence ' + row.defence, 'armour ' + row.armour, row.persistent && 'Persistent'));
    }
    for (const entry of type === 'wandering' ? children : [item]) {
      const r = entry.row;
      if (entry !== item) label(name(r));
      if (r.weight != null || r.activation) note(join(r.activation && pretty(r.activation),
        'Weight ' + (r.weight ?? 4), r.once && 'Once', r.repeat_weight && 'Repeat ' + r.repeat_weight));
      cue(r.cue || r);
      conditions(r);
      references(entry).forEach(related);
    }
    if (type === 'edges') encounters(row.id);
    if (type === 'triggers' && ids.get(row.stage)?.type === 'stages')
      ids.get(row.stage).children.forEach(option);
  }
}
