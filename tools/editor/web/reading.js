const cast = new Map([
  ["keeper", "Elsbeth Leitner"], ["fighter", "Katryne Blome"],
  ["specialist", "Juliana Schlosser"], ["scholar", "Lorenzo Fasoli"],
  ["cleric", "Mogens Pedersen"]
]);

// The workbench recreates its preview on each edit. Keep only the reading
// position here, never a scene or a control from a previous render.
let picked;

function element(tag, style, text) {
  const node = document.createElement(tag);
  node.className = "reading-" + style;
  if (text !== undefined) node.textContent = text;
  return node;
}

function speakerName(ctx, id) {
  if (!cast.has(id)) return "Speaker";
  if (id === "keeper") return cast.get(id);
  return ctx.get(`dialogue/introductions/${id}.json`)?.name || cast.get(id);
}

function illustration(speakers) {
  const stage = element("div", "stage");
  stage.setAttribute("aria-hidden", "true");
  for (const id of speakers) {
    const portrait = element("img", "portrait");
    portrait.alt = "";
    portrait.src = `./assets/${id}.png`;
    portrait.dataset.speaker = id;
    stage.append(portrait);
  }
  return stage;
}

function transcript(host, ctx, lines, speakers) {
  for (const line of lines) {
    const words = line?.text || "…";
    if (line?.speaker === "narrator") {
      host.append(element("p", "narration", words));
      continue;
    }
    const turn = element("p", "turn");
    const name = element("span", "name", speakerName(ctx, line?.speaker));
    if (line?.speaker === speakers[0]) name.classList.add("reading-left");
    turn.append(name, document.createTextNode(words));
    host.append(turn);
  }
}

function button(ctx, style, label, icon) {
  const control = element("button", style);
  control.type = "button";
  const mark = ctx.icon(icon);
  mark.setAttribute("aria-hidden", "true");
  control.append(element("span", "label", label), mark);
  return control;
}

function replies(host, ctx, choices, speakers) {
  // A move should follow the chosen reply. During typing, the slot is stable.
  let selection = -1;
  if (picked && picked.path === ctx.path) {
    selection = choices.findIndex(reply => reply?.text === picked.text);
    if (selection < 0 && choices.length >= picked.count) selection = picked.index;
    if (!choices[selection]) selection = -1;
  }
  if (!choices.length) {
    picked = undefined;
    return;
  }

  const branch = element("div", "branch");
  host.append(branch);
  function show() {
    branch.replaceChildren();
    picked = selection < 0 ? undefined : {
      path: ctx.path, index: selection, count: choices.length, text: choices[selection]?.text
    };
    if (selection < 0) {
      branch.append(element("div", "prompt", "Choose a reply"));
      choices.forEach((reply, index) => {
        const option = button(ctx, "choice", reply?.text || "Untitled reply", "arrow");
        option.onclick = () => {
          selection = index;
          show();
          branch.querySelector("button").focus();
        };
        branch.append(option);
      });
      return;
    }
    const reply = choices[selection] ?? {};
    const back = button(ctx, "back", "Change reply", "back");
    back.onclick = () => {
      const previous = selection;
      selection = -1;
      show();
      branch.querySelectorAll("button")[previous].focus();
    };
    branch.append(back);
    transcript(branch, ctx, [{speaker: "keeper", text: reply.text}], speakers);
    if (Array.isArray(reply.lines)) transcript(branch, ctx, reply.lines, speakers);
  }
  show();
}

export function renderReading(host, ctx) {
  const lines = Array.isArray(ctx.value?.lines) ? ctx.value.lines : [];
  const speakers = [...new Set(lines.map(line => line?.speaker).filter(id => cast.has(id)))]
    .sort((a, b) => Number(b === "keeper") - Number(a === "keeper")).slice(0, 2);
  const page = element("div", "page");
  page.append(illustration(speakers));
  if (!lines.length) page.append(element("p", "narration", "Add a line to begin the scene."));
  transcript(page, ctx, lines, speakers);
  replies(page, ctx, Array.isArray(ctx.value?.choices) ? ctx.value.choices : [], speakers);
  host.append(page);
}
