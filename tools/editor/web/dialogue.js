const names = {
  keeper: "Elsbeth", fighter: "Katryne", scholar: "Lorenzo",
  specialist: "Juliana", cleric: "Mogens", narrator: "Narrator"
};
const triggers = {
  minor: ["any"], situational: ["morning", "afternoon", "evening", "night"],
  plot: ["level-1", "level-2", "level-3", "level-4", "level-5"],
  pair: ["friendship", "rivalry"]
};
const statuses = ["unfinished", "approved"];
const speakers = Object.keys(names);
const scenePath = /^dialogue\/personas\/scenes\/[^/]+\.json$/;

function cast(lines) {
  return new Set(Array.isArray(lines) ? lines.map(l => l?.speaker).filter(s => s !== "narrator") : []);
}

function fields(value, keys) {
  return value && typeof value === "object" && !Array.isArray(value) &&
    Object.keys(value).length === keys.length && keys.every(k => Object.hasOwn(value, k));
}

function validText(text) {
  return typeof text === "string" && /[^\p{White_Space}\x1c-\x1f]/u.test(text) && !/\p{Cs}/u.test(text);
}

// Match Python str.strip(), including the record separators.
function strip(text) {
  const space = /[\p{White_Space}\x1c-\x1f]/u;
  let start = 0, end = text.length;
  while (start < end && space.test(text[start])) start++;
  while (end > start && space.test(text[end - 1])) end--;
  return text.slice(start, end);
}

// Keep in sync with tools/dialogue/dialogue.py for version 2 scenes.
export function validateDialogue(ctx) {
  const scene = ctx.value;
  const keys = ["id", "status", "trigger", "type", "lines"];
  if (scene && Object.hasOwn(scene, "choices")) keys.push("choices");
  if (!fields(scene, keys)) return ["Expected id, status, type, trigger, lines and optional choices."];
  const errors = [];
  const pair = scene.type === "pair";
  const opening = cast(scene.lines);
  if (typeof scene.id !== "string" || !/^[a-z0-9]+(-[a-z0-9]+)*$/.test(scene.id))
    errors.push("Use a lowercase ID with letters, digits and single hyphens.");
  else if (scenePath.test(ctx.path) && ctx.path.match(/\/\d{4}-(.+)\.json$/)?.[1] !== scene.id)
    errors.push("The ID must match the numbered scene filename.");
  if (!statuses.includes(scene.status)) errors.push("Choose Unfinished or Approved.");
  if (typeof scene.type !== "string" || !Object.hasOwn(triggers, scene.type) ||
      !triggers[scene.type].includes(scene.trigger)) errors.push("Choose a trigger for this type.");

  function checkLines(lines, allowed, label) {
    if (!Array.isArray(lines) || !lines.length) return errors.push(label + " needs at least one line.");
    lines.forEach((line, i) => {
      const row = label + " line " + (i + 1);
      if (!fields(line, ["speaker", "text"])) return errors.push(row + " needs speaker and text only.");
      if (!speakers.includes(line.speaker) || !allowed.has(line.speaker))
        errors.push(row + " needs a speaker from this scene or the narrator.");
      if (!validText(line.text)) errors.push(row + " needs text.");
    });
  }
  checkLines(scene.lines, new Set(speakers), "Opening");
  if (opening.size !== 2 || opening.has("keeper") === pair)
    errors.push(pair ? "Use two adventurers without Elsbeth." : "Include Elsbeth and one adventurer in the opening.");

  if (Object.hasOwn(scene, "choices")) {
    if (pair) errors.push("Pair conversations cannot have player replies.");
    if (!Array.isArray(scene.choices) || scene.choices.length < 2)
      errors.push("Add at least two replies or remove all replies.");
    const seen = new Set();
    const allowed = new Set([...opening, "narrator"]);
    if (Array.isArray(scene.choices)) scene.choices.forEach((choice, i) => {
      const label = "Reply " + (i + 1);
      if (!fields(choice, ["text", "lines"])) return errors.push(label + " needs text and lines only.");
      if (!validText(choice.text)) errors.push(label + " needs text.");
      else {
        const text = strip(choice.text);
        if (seen.has(text)) errors.push(label + " repeats an earlier reply.");
        seen.add(text);
      }
      checkLines(choice.lines, allowed, label);
    });
  }

  for (const path of ctx.paths) {
    if (path === ctx.path || !scenePath.test(path)) continue;
    const other = ctx.get(path);
    if (other?.id === scene.id) errors.push("This ID is already used in " + path.split("/").pop() + ".");
    if (pair && other?.type === "pair" && opening.size === 2) {
      const otherCast = cast(other.lines);
      if (otherCast.size === 2 && [...opening].every(s => otherCast.has(s)))
        errors.push("This pair already appears in " + path.split("/").pop() + ".");
    }
  }
  return errors;
}

function el(tag, cls, text) {
  const node = document.createElement(tag);
  if (cls) node.className = cls;
  if (text !== undefined) node.textContent = text;
  return node;
}

function select(label, value, options, onChange) {
  const menu = el("select");
  menu.setAttribute("aria-label", label);
  for (const key of options.includes(value) ? options : [value, ...options]) {
    const title = speakers.includes(key) ? names[key] : String(key).replace("-", " ").replace(/^./, c => c.toUpperCase());
    menu.add(new Option(title, key, false, key === value));
  }
  menu.onchange = () => onChange(menu.value);
  return menu;
}

function writing(ctx, label, obj, placeholder) {
  const area = el("textarea");
  area.rows = 1;
  area.setAttribute("aria-label", label);
  area.placeholder = placeholder;
  area.value = obj.text;
  const resize = () => {
    area.style.height = "auto";
    area.style.height = area.scrollHeight + 2 + "px";
  };
  const manual = !CSS.supports("field-sizing", "content");
  if (manual) requestAnimationFrame(resize);
  area.oninput = () => {
    obj.text = area.value;
    if (manual) resize();
    ctx.change();
  };
  return area;
}

function portrait(ctx, speaker) {
  const circle = el("span", "dlg-face");
  circle.setAttribute("aria-hidden", "true");
  if (!speakers.includes(speaker) || speaker === "narrator") circle.append(ctx.icon("book"));
  else {
    const img = el("img");
    img.alt = "";
    img.src = "./assets/" + speaker + ".png";
    circle.append(img);
  }
  return circle;
}

export function renderDialogue(host, ctx) {
  const scene = ctx.value;
  const root = el("div", "dlg");
  host.append(root);
  const editable = lines => Array.isArray(lines) &&
    lines.every(line => typeof line?.speaker === "string" && typeof line.text === "string");
  if (!editable(scene?.lines) || !["type", "trigger", "status", "id"].every(k => typeof scene[k] === "string") ||
      ("choices" in scene && !(Array.isArray(scene.choices) &&
        scene.choices.every(c => typeof c?.text === "string" && editable(c.lines))))) {
    root.append(el("p", "", "Check the scene fields before editing. " + validateDialogue(ctx).join(" ")));
    return;
  }
  const pair = scene.type === "pair";
  const people = [...cast(scene.lines)].filter(s => speakers.includes(s));
  const options = pair ? speakers.filter(s => s !== "keeper") : speakers;

  function refresh(label) {
    ctx.refresh();
    // Structural edits replace the controls. Keep the next keystroke in the script.
    if (label) requestAnimationFrame(() => {
      document.querySelector('.dlg [aria-label="' + label + '"]')?.focus();
    });
  }

  function button(icon, label, action, caption) {
    const b = el("button", caption ? "dlg-add" : "dlg-tool");
    b.type = "button";
    b.title = label;
    b.setAttribute("aria-label", label);
    b.append(ctx.icon(icon));
    if (caption) b.append(caption);
    b.onclick = action;
    return b;
  }

  const details = el("div", "dlg-details");
  function field(label, key, values) {
    const slot = el("label", "", label);
    slot.append(select(label, scene[key], values, value => {
      scene[key] = value;
      if (key === "type") {
        scene.trigger = triggers[value][0];
        refresh("Type");
      } else ctx.change();
    }));
    details.append(slot);
  }
  field("Type", "type", Object.keys(triggers));
  field("Trigger", "trigger", Object.hasOwn(triggers, scene.type) ? triggers[scene.type] : []);
  field("Status", "status", statuses);
  const id = el("div", "dlg-id", "Scene ID ");
  id.append(el("code", "", scene.id));
  root.append(details, id);

  function controls(items, i, label, remove) {
    const tools = el("div", "dlg-tools");
    for (const [direction, offset] of [["up", -1], ["down", 1]]) {
      const to = i + offset;
      const b = button(direction, "Move " + label(i) + " " + direction, () => {
        [items[i], items[to]] = [items[to], items[i]];
        refresh(label(to));
      });
      b.disabled = to < 0 || to >= items.length;
      tools.append(b);
    }
    tools.append(button("trash", "Remove " + label(i), remove));
    return tools;
  }

  function script(parent, lines, section, opening) {
    const label = i => section + " line " + (i + 1);
    function add(index, narration) {
      const last = lines.slice(0, index).reverse().find(line => line.speaker !== "narrator")?.speaker;
      const speaker = narration ? "narrator" : people.find(s => s !== last) ||
        options.find(s => s !== last && s !== "narrator");
      lines.splice(index, 0, { speaker, text: "" });
      refresh(label(index));
    }
    lines.forEach((line, i) => {
      const row = el("div", "dlg-row" + (line.speaker === "narrator" ? " dlg-narration" : ""));
      const top = el("div", "dlg-top");
      const who = label(i) + " speaker";
      const menu = select(who, line.speaker, opening ? options : [...people, "narrator"], value => {
        line.speaker = value;
        refresh(who);
      });
      const tools = controls(lines, i, label, () => {
        lines.splice(i, 1);
        refresh(lines.length ? label(Math.min(i, lines.length - 1)) : section + " add line");
      });
      tools.prepend(button("plus", "Insert after " + label(i), () => add(i + 1, false)));
      top.append(menu, tools);
      row.append(portrait(ctx, line.speaker), top, writing(ctx, label(i), line,
        line.speaker === "narrator" ? "Describe the action…" : "Write a line…"));
      parent.append(row);
    });
    const actions = el("div", "dlg-actions");
    actions.append(button("plus", section + " add line", () => add(lines.length, false), "Add line"),
      button("book", section + " add narration", () => add(lines.length, true), "Add narration"));
    parent.append(actions);
  }

  root.append(el("h3", "dlg-heading", "Opening"));
  script(root, scene.lines, "Opening", true);
  if (pair && !scene.choices) return;
  root.append(el("h3", "dlg-heading", "Elsbeth’s replies"));
  const label = i => "Reply " + (i + 1);
  scene.choices?.forEach((choice, i, choices) => {
    const branch = el("section", "dlg-branch");
    const top = el("div", "dlg-top");
    top.append(el("strong", "", label(i)), controls(choices, i, label, () => {
      if (!window.confirm("Remove " + label(i) + " and all its lines?")) return;
      choices.splice(i, 1);
      if (!choices.length) delete scene.choices;
      refresh(choices.length ? label(Math.min(i, choices.length - 1)) : "Add replies");
    }));
    branch.append(top, writing(ctx, label(i), choice, "What does Elsbeth say?"));
    script(branch, choice.lines, label(i), false);
    root.append(branch);
  });
  if (pair) return;
  const caption = scene.choices?.length ? "Add reply" : "Add replies";
  root.append(button("plus", caption, () => {
    const choices = scene.choices ??= [];
    const start = choices.length;
    const speaker = people.find(s => s !== "keeper") || "fighter";
    for (let i = 0; i < (start ? 1 : 2); i++)
      choices.push({ text: "", lines: [{ speaker, text: "" }] });
    refresh(label(start));
  }, caption));
}
