"""Compare the designer's v2 import with the editable Reifenstein pack. Never writes files."""

import argparse
import csv
import difflib
import json
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from content import assemble

INDEX = Path(__file__).resolve().parents[2] / "content/dungeons/reifenstein/pack.json"


def require(condition, message):
    if not condition:
        raise ValueError(message)


def table(folder, name, key="id"):
    with (folder / f"{name}.tsv").open(encoding="utf-8", newline="") as stream:
        result = {}
        reader = csv.DictReader(stream, delimiter="\t")
        for row in reader:
            label = f"{name} line {reader.line_num}"
            require(None not in row and all(v and v.strip() for v in row.values()), label)
            require(row[key] not in result, f"Repeated {key} in {label}")
            result[row[key]] = row
        return result


def connection(a, b):
    return "-".join(sorted((a, b)))


def check_graph(graph, rooms, passages):
    landings = {room["id"]: room for room in graph["rooms"]}
    require(len(graph["rooms"]) == 66 and landings.keys() == rooms.keys() ==
            {f"{i:02}" for i in range(1, 67)}, "Room key coverage")
    edges = {edge["id"]: edge for edge in graph["edges"]}
    require(len(graph["edges"]) == len(edges) == 91 and edges.keys() == passages.keys(),
            "Passage key coverage")
    neighbors = {key: set() for key in rooms}
    for key, edge in edges.items():
        a, b = edge["a"], edge["b"]
        require(a != b and key == connection(a, b), f"Endpoints for {key}")
        require(landings[b]["landing_m"] - landings[a]["landing_m"] == edge["vertical_m_a_to_b"],
                f"Elevation for {key}")
        require((landings[a]["sheet"] != landings[b]["sheet"]) == (edge["kind"] == "transfer"),
                f"Transfer for {key}")
        require(edge.get("rig_from", a) in (a, b), f"Rigging for {key}")
        neighbors[a].add(b)
        neighbors[b].add(a)
    for key, room in landings.items():
        require(set(room["routes"]) == neighbors[key], f"Room exits for {key}")
    require(len(graph["observations"]) == 12, "Remote observations")
    for observation in graph["observations"]:
        require(observation["origin"] in rooms and observation["target"] in rooms,
                "Observation endpoints")

    # Traversable after setup, even if no secret was ever discovered.
    reached = {graph["entry"]}
    pending = list(reached)
    while pending:
        a = pending.pop()
        for b in neighbors[a] - reached:
            if edges[connection(a, b)]["access"] != "concealed":
                reached.add(b)
                pending.append(b)
    require(reached == rooms.keys(), f"Secret required for {rooms.keys() - reached}")

    require(len(graph["walks"]) == 15 and sum(w["bulky"] for w in graph["walks"]) == 4,
            "Walk coverage")
    for walk in graph["walks"]:
        route = walk["rooms"]
        setup = set()
        for a, b in zip(route, route[1:]):
            edge = edges[connection(a, b)]
            freight = edge["bulky_load_or_carried_person"]
            if walk["bulky"] and freight != "free":
                require(freight != "no", f"Blocked freight at {edge['id']}")
                setup.add(freight)
        require(setup == set(walk["required_freight_setup"]), f"Freight for {walk['name']}")
        if walk["bulky"]:
            require(route[-1] == graph["entry"], f"Return for {walk['name']}")


def rf(key):
    return "rf-" + key


def cue(key, text, dark=None):
    value = {"id": rf(key), "text": text}
    if dark:
        value["dark_text"] = dark
    return value


def primary(row):
    return cue(row["id"] + "-cue", row["light"], row["dark"])


def layout(folder):
    graph = json.loads((folder / "Reifenstein-graph-v2.json").read_text(encoding="utf-8"))
    rooms = table(folder, "rooms")
    passages = table(folder, "passages")
    check_graph(graph, rooms, passages)
    require(graph["entry"] == "01" and graph["travel_watches_each_way"] == 2, "Castle road")
    site = dict(kind="pointcrawl", schema_version=1, id="reifenstein", name="Reifenstein",
                anchor=dict(map="sterzing-stage-b", x=895, y=777, width=1769, height=1388),
                approach=dict(id="rf-approach", **{"from": "sterzing"}, to="rf-01",
                              outward_watches=2, homeward_watches=2, encounters_in_six=0),
                rooms=[], edges=[], rumours=[], pickups=[], cues=[], flags=[], visit_flags=[],
                triggers=[], stages=[], opponents=[], wandering=[], objectives=[])
    for room in graph["rooms"]:
        key = room["id"]
        site["rooms"].append(dict(id=rf(key), name=room["name"], cue=primary(rooms[key])))
    for edge in graph["edges"]:
        key = edge["id"]
        row = passages[key]
        item = {"id": rf(key), "from": rf(edge["a"]), "to": rf(edge["b"]),
                "feet": int(row["feet"]), "cue": primary(row),
                "freight": edge["bulky_load_or_carried_person"]}
        if edge["access"] == "concealed":
            item["concealed"] = True
        site["edges"].append(item)
    text = (folder / "Reifenstein-v2.md").read_text(encoding="utf-8").splitlines()
    for key, line in zip(["baggage", "porter"], [106, 107]):
        quote = text[line - 1]
        require(quote.startswith("- “"), "Check rumour source")
        site["rumours"].append(dict(id=rf(key + "-rumour"), subject="reifenstein", weight=12,
                                    repeat_weight=2, text=quote[2:], grants=["rf-01", "rf-approach"]))
    for key, row in table(folder, "treasure").items():
        site["pickups"].append(dict(id=rf(key), room=rf(row["room"]), name=row["name"],
                                    silver=int(row["silver"]), kind=row["kind"], load=row["load"],
                                    hidden=True))
    require(len(site["pickups"]) == 39 and sum(p["silver"] for p in site["pickups"]) == 20000,
            "Fixed treasure ledger")
    return site, graph


def compare(site, index, diff=False):
    current = assemble(index)
    before = json.dumps(current, ensure_ascii=False, indent=2)
    after = json.dumps(site, ensure_ascii=False, indent=2)
    if before == after:
        return
    if diff:
        for line in difflib.unified_diff(before.splitlines(), after.splitlines(),
                                         fromfile=str(index), tofile="v2 import", lineterm=""):
            print(line)
    raise ValueError(f"{index} differs from v2 import. Review with --diff and edit the source files.")


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("source", type=Path, help="directory with the v2 graph, adventure and TSVs")
    mode = parser.add_mutually_exclusive_group()
    mode.add_argument("--check", action="store_true", help="compare against editable sources (default)")
    mode.add_argument("--diff", action="store_true", help="also print differences from the v2 import")
    mode.add_argument("--preview", action="store_true", help="print the validated v2 import as JSON only")
    args = parser.parse_args(argv)
    try:
        site, graph = layout(args.source)
        author(site, graph, args.source)
        validate(site, graph)
        if args.preview:
            print(json.dumps(site, ensure_ascii=False, indent=2))
            return
        compare(site, INDEX, args.diff)
    except (OSError, ValueError) as error:
        parser.exit(1, f"reifenstein: {error}\n")
    print(", ".join(f"{len(site[k])} {k}" for k in
                    ("rooms", "edges", "pickups", "triggers", "stages", "objectives")))


def needs(*flags, clear=(), item=None, known=None, watch=None, at=None, min_mobile=None, tools=(), spend=()):
    req = {"set": list(map(rf, flags)), "clear": list(map(rf, clear))}
    if item:
        req["item"] = rf(item)
    if known:
        req["known_cue"] = rf(known)
    if min_mobile:
        req["min_mobile"] = min_mobile
    if watch:
        req["watch"] = watch
    if at:
        req["at_room"] = rf(at)
    if tools or spend:
        kit = [{"any_of": group.split()} for group in tools]
        kit.extend({"any_of": group.split(), "consume": True} for group in spend)
        req["equipment"] = [{"all_of": kit}]
    return req


def effect(kind, key, **values):
    return dict(kind=kind, id=rf(key), **values)


def mark(key):
    return effect("set-flag", key)


def clear(key):
    return effect("clear-flag", key)


def report(key, text):
    return effect("report", key, value=text)


def witness(key):
    return effect("witness", key)


def hurt(key, text):
    return effect("damage", key, value=text, damage={"dice": 1, "faces": 4})


def outcome(effects, then=None):
    value = {"effects": list(effects)}
    if then:
        value["next"] = rf(then)
    return value


def option(key, *effects, weight=4, turns=0, req=None, check=None, fail=(), then=None,
           otherwise=None, purpose=None):
    row = dict(id=rf(key), weight=weight, turns=turns, result=outcome(effects, then))
    if req:
        row["requires"] = req
    if check:
        row["check"] = dict(kind=check) if isinstance(check, str) else check
        row["failure"] = outcome(fail, otherwise)
    if purpose:
        row["purpose"] = purpose
    return row


def stage(site, key, options):
    site["stages"].append(dict(id=rf(key), options=options))


def scene(site, location, key, text, options, *, req=None, activation="optional", weight=4,
          light=True, purpose=None, dark=None):
    row = dict(id=rf("act-" + key), location=rf(location), activation=activation,
               cue=cue(key + "-cue", text, dark), stage=rf(key), weight=weight, requires_light=light)
    if req:
        row["requires"] = req
    if purpose:
        row["purpose"] = purpose
    site["triggers"].append(row)
    stage(site, key, options)


def pickup(key):
    return [effect("expose", key), effect("take", key), mark("found-" + key)]


def flags(site, visits):
    setters = {e["id"] for s in site["stages"] for o in s["options"]
               for result in ("result", "failure") for e in o.get(result, {}).get("effects", [])
               if e["kind"] == "set-flag"}
    require("rf-authorized" not in setters, "Orders must come from the keeper")
    site["visit_flags"] = sorted(set(map(rf, visits)) | {"rf-authorized"})
    site["flags"] = sorted((setters | {"rf-joint-complete"}) - set(site["visit_flags"]))


def difficulty(kind, chance):
    return dict(kind=kind, chance=chance)


def hostile(key):
    return dict(kind="combat", subject=rf(key))


def gates(site, graph, visits):
    edges = {e["id"]: e for e in site["edges"]}
    for link in graph["edges"]:
        if link["access"] == "open":
            continue
        key = link["id"]
        edge = edges[rf(key)]
        opened = "open-" + key
        both = key not in {"02-03", "17-26", "16-54"}
        if key == "08-49":
            opened = "leaf-down"
        if key == "24-58":
            opened = "lift-repaired"
        if (link["access"] == "conditional" and key not in {"08-49", "24-58", "30-34"}) or key in {"11-33", "33-37"}:
            visits.add(opened)
        edge["inward_flag"] = rf(opened)
        if both:
            edge["outward_flag"] = rf(opened)
        grants = [mark(opened)]
        blocked = [effect("avoid-passage", key)]
        methods = []

        def allow(method, text, *extra, **kwargs):
            methods.append(option(method, *grants, *extra, report(method, text), **kwargs))

        def attempt(method, test, passed, missed, *extra, harm=None, **kwargs):
            failure = [*blocked, harm or report(method, missed)]
            allow(method, passed, *extra, check=test, fail=failure, **kwargs)

        if key == "02-03":
            allow("dry-hands", "The old porter returned our greeting.", req=needs(known="veit", clear=["alarm"]))
            allow("worker", "The attendants spoke for us at the wicket.", req=needs("goodwill", clear=["alarm"]))
            allow("follow-cart", "The carter vouched for us. We followed his bread cart through.",
                  req=needs(watch="morning", clear=["alarm"]), weight=14)
            attempt("petition", difficulty("leadership", 4), "The older porter waved us through.",
                    "The porters turned us away. The path by the church was still open.",
                    req=needs(clear=["alarm"]), weight=10)
            attempt("force-wicket", "doors", "The wicket split. The alarm went up.",
                    "The oak held.", mark("alarm"), turns=1, weight=1, purpose="risk")
        elif key == "08-49":
            allow("turn-winch", "We lowered the leaf from the court.", req=needs(at="08"))
            attempt("hook-leaf", "climb", "We climbed across and lowered the leaf.",
                    "The hook slipped.", req=needs(at="49", tools=["grappling-hook"]), turns=1)
        elif key == "06-09":
            allow("secure-ring", "We secured a line through the ring before crossing.",
                  mark("ring-secured"), req=needs(spend=["rope"]), weight=14, turns=1)
            allow("use-ring", "The line was still secured to the ring.", req=needs("ring-secured"), weight=24)
            attempt("cross-ledge", difficulty("chance", 5), "We edged along the shelf.",
                    "", harm=hurt("slip", "The shelf broke away under a boot."), purpose="risk",
                    req=needs(clear=["ring-secured"]))
        elif key == "09-10":
            allow("unlatch", "We lifted the catch from the tubs.", req=needs(at="10"))
            allow("hook-catch", "The hook caught the latch above the sill.",
                  req=needs(at="09", tools=["grappling-hook"]))
        elif key == "06-11":
            allow("pull-pegs", "Behind the pegs a board swung free. We passed our light ahead.", turns=1)
            allow("pry-boards", "The bar lifted the boards.", req=needs(tools=["crowbar"]))
        elif key == "09-57":
            allow("iron-dogs", "We climbed the iron dogs beside the barred grille.",
                  req=needs(spend=["rope"]), turns=1)
        elif key == "11-33":
            allow("climb-line", "We found the line still in place beside the pipe.", req=needs("riser-line"))
            allow("lower-rope", "We lowered a line down the dry shaft beside the pipe.",
                  mark("riser-line"), req=needs(at="11", spend=["rope"], clear=["riser-line"]), turns=1)
            allow("scale-riser", "We followed the salt streak up from the wheel and climbed the dry shaft.",
                  req=needs(at="33", tools=["crampons grappling-hook"]), turns=1)
        elif link.get("rig_from"):
            allow("rig-" + key, "We made a line fast at the top. It held in both directions.",
                  req=needs(at=link["rig_from"], spend=["rope"]), turns=1)
        elif key == "17-26":
            allow("use-leave", "The court’s leave took us past the guard.", req=needs("leave"), weight=24)
            attempt("bluff-gaoler", difficulty("leadership", 2), "The gaoler accepted our story.",
                    "The gaoler told us to get leave at court.", req=needs(clear=["leave"]))
            attempt("break-bar", "doors", "The bar gave way with a crack.", "The bar held.",
                    mark("alarm"), weight=1, turns=1, purpose="risk")
        elif key == "26-58":
            allow("wedge-grille", "The wedge held the grille above the stair.",
                  effect("consume", "wedges"), mark("wedged"), req=needs(item="wedges"), weight=12)
            allow("spike-grille", "We pinned the grille up.", mark("wedged"),
                  req=needs(spend=["spike-iron spike-wooden"]), weight=12)
            allow("secured-grille", "The grille was still propped.", req=needs("wedged"))
            attempt("hold-grille", difficulty("strength", 5), "We hauled up the grille by hand.",
                    "The grille dropped. The stair stayed shut.", req=needs(min_mobile=2, clear=["wedged"]))
        elif key == "24-58":
            for pawl in ("pawl-kiln", "pawl-harness", "pawl-powder"):
                allow("fit-" + pawl, "The pawl caught. The box of type balanced the cage.",
                      effect("consume", pawl), mark("pawl-fitted"),
                      req=needs(at="24", item=pawl, clear=["ballast-missing", "pawl-fitted"]), turns=1)
        elif key == "30-34":
            allow("use-deck", "The pinned deck took our weight.", req=needs("deck-repaired"))
            allow("handline", "We stretched a handline across the gap. It would never carry a chest.",
                  req=needs(spend=["rope"], clear=["deck-repaired"]), turns=1)
        elif key == "46-47":
            allow("use-pump", "The primed pump kept the sill dry.", req=needs("pump-primed"), weight=12)
            attempt("swim", difficulty("strength", 4), "We swam across on a line.", "",
                    req=needs(spend=["rope"], clear=["pump-primed"]),
                    harm=hurt("flood", "The flood dashed us against the sill."), purpose="risk")
        elif key == "33-37":
            allow("slack", "We waited for slack water and took the narrow ledge.", turns=2)
            allow("dry-scour", "The stopped wheel left the ledge dry.", req=needs("diverted"))
        elif key == "39-62":
            allow("dig-elbow", "We dug out the soft plug and climbed through on a short line.",
                  req=needs(spend=["rope"]), turns=1)
        elif key == "40-44":
            allow("clip", "We clipped onto the beam chain.", req=needs(tools=["rope"]))
            attempt("crawl", "climb", "We crawled the length of the beam.", "The beam rocked. We backed off.")
        elif key == "38-39":
            allow("pilot", "Reed guided us over the wicker.", req=needs("reed-free"))
            attempt("balance", difficulty("chance", 4), "We crossed the wicker with empty hands.",
                    "We turned back as the basket tipped.")
        elif key == "22-27":
            allow("turn-tooth", "The tooth turned. A tread rose behind the shelves.",
                  req=needs(at="22", item="stair-key"))
            allow("lift-tread", "We raised a tread behind the wreckage.", req=needs(at="27"), turns=1)
        elif key == "27-28":
            allow("knock", "Lukas’s knock brought an answer. We cleared the little hatch.",
                  req=needs(known="lukas"), turns=1)
            attempt("uncover", "search", "We uncovered a hatch beneath the fallen shelves.",
                    "The shelves would not move.", turns=1)
        elif key == "25-29":
            allow("drain", "We followed the trickle beneath the straw.", turns=1)
            allow("slip", "Reed led us straight to the drain.", req=needs("reed-free"))
        elif link["access"] == "concealed":
            detail = {
                "11-52": "The hollow brick slid back. We cleared ash out of the squeeze.",
                "14-21": "The draught led us into a duct behind the press.",
                "16-20": "We turned the pin. The rack swung back under the mirror.",
                "38-42": "We found the hole behind a plaster hand near the basket.",
                "43-63": "We felt cold air under the loose rim. Packs had to go first.",
                "44-48": "We followed a cold draught to a rail along the dry rim.",
            }[key]
            attempt("inspect-" + key, "search", detail, "We could make nothing of the marks.", turns=1)
        else:
            if key == "25-26":
                allow("bolt", "Reed slipped the bolt from the cell.", req=needs("reed-free"))
            if key in {"08-12", "12-20", "32-58"}:
                allow("show-tally", "The watch accepted the tally.", req=needs(item="watch-tally"), weight=14)
            if key in {"13-54", "15-16", "13-15"}:
                allow("with-konrad", "The watch stepped aside for Konrad.", req=needs("consent"), weight=18)
            if key in {"13-54", "15-16", "35-39"}:
                allow("show-seal", "The commander's seal opened the way.", req=needs(item="signet"), weight=14)
            if key in {"13-19", "35-39"}:
                allow("evening-gap", "The evening count had drawn the watch away.",
                      req=needs(watch="evening", clear=["alarm"]), weight=14)
            if key in {"16-54", "13-54", "17-21"}:
                allow("court-escort", "The usher let us through.", req=needs("leave"), weight=12)
            if key in {"28-31", "31-36"}:
                allow("after-relief", "The relief tally was enough for passage.", req=needs("handover"), weight=18)
                allow("blind-strip", "We took the blind side under cover of the silent gun.", req=needs("gun-safe"))
                allow("signal", "The sentry recognized the white flag.",
                      req=needs(item="cloth", clear=["reinforced"]), weight=10)
                allow("evade", "Without the sight they could not follow our movement.",
                      req=needs("sight-removed", clear=["reinforced"]), weight=6)
                attempt("assault", hostile("guard"), "The guard fell back from the barricade.",
                        "We abandoned the crossing under fire.", mark("alarm"), purpose="risk")
            if key == "42-43":
                allow("bearers", "The keepers waved us past.", req=needs("welcome"))
            attempt("work-lock", "tinkering", "We eased the fastening back.", "We failed to open the way.", turns=1)
            attempt("force", "doors", "The barrier gave way. Someone called for help.", "The barrier held.",
                    mark("alarm"), turns=1, purpose="risk", weight=2)
        # A visible tell alone must never open the passage, even in reverse.
        methods.append(option("turn-aside", *blocked, weight=1, purpose="safe"))
        scene(site, key, "cross-" + key, edge["cue"]["text"], methods, activation="approach",
              req=needs(clear=[opened], at=link["a"] if not both else None), light=False,
              dark=edge["cue"]["dark_text"])


def final_pool(site):
    site["cues"].append(cue("warning", "Every hand closed at once. The brass cap guards a second pin. "
                             "Drain the pool and the thing below will reach Sterzing through the springs."))
    scene(site, "40", "optics", "The sighting tube has two empty sockets.", [
        option("measure", report("mark", "The water was level with the upper mark.")),
        option("fit-sight", witness("warning"), req=needs(item="sight"), weight=12),
        option("fit-lens", witness("warning"), req=needs(item="amber"), weight=12)])
    for room, subject in [("46", "A scale shows a clenched hand beside a spring."),
                          ("48", "The hands below move with the ripples.")]:
        scene(site, room, "study-" + room, subject,
              [option("trace-brake", witness("warning"), turns=1)])
    scene(site, "47", "stop", "The handle has room to move as far as the notch.", [
        option("first", mark("first-stop"), witness("warning"),
               report("shelf", "The lever stopped against iron. A shelf rose clear of the water.")),
        option("leave-stop", purpose="safe", weight=2)],
        req=needs(clear=["released"]), weight=10)
    scene(site, "47", "cap", "The brass cap covers a second pin.", [
        option("unseal", mark("cap-off"), report("unsealed", "We lifted the cap. The pin was still in place."), turns=1),
        option("reset", clear("first-stop"), report("reset", "We returned the handle to its stop."), weight=1)],
        req=needs("authorized", "first-stop", clear=["released", "cap-off"]))
    scene(site, "47", "pin", "The last pin is bare. Beyond it the bowl will tip.", [
        option("draw-pin", mark("released"), report("released", "We drew the last pin. The bowl tipped.")),
        option("restore-stop", clear("first-stop"), clear("cap-off"), weight=1)],
        req=needs("authorized", "first-stop", "cap-off", clear=["released"]))


def bell(site):
    badge = pickup("badge")
    alarm = [mark("alarm"), clear("leaf-down")]
    scene(site, "18", "bell", "At chest height a jewelled badge stops the iron tongue. "
          "The wind tugs at it. A stair bends out of sight.", [
        option("leave-badge", report("still", "We left the badge in place."), purpose="safe"),
        option("bare-hands", then="crossing", weight=6),
        option("replace-gag", check="tinkering", then="quiet", otherwise="failed-swap",
               req=needs(spend=["paper candle soap"]), weight=8),
        option("bind-bell", *badge, mark("muffled"), req=needs(spend=["rope bedroll padded-doublet"]),
               weight=6),
        option("hard-yank", *badge, *alarm, then="lantern", weight=1, purpose="risk")],
        req=needs(clear=["found-badge"]))
    stage(site, "quiet", [option("leave-gag", *badge, report("swap", "The new gag held. We slipped away."))])
    stage(site, "failed-swap", [
        option("replace-badge", report("replace", "The scrap fell out. We put the badge back.")),
        option("risk-crossing", then="crossing")])
    stage(site, "crossing", [
        option("release-tongue", *badge, *alarm, check=difficulty("chance", 3), then="lantern",
               fail=[*badge, report("safe-crossing", "The last of us got clear before the next gust.")])])
    stage(site, "lantern", [
        option("hide", check=difficulty("chance", 3),
               fail=[report("seen", "The lantern turned our way.")], otherwise="watchman"),
        option("face-watchman", then="watchman")])
    stage(site, "watchman", [
        option("fight-watch", check=hostile("lantern-guard"), fail=[effect("withdraw", "guard-retreat")]),
        option("flee-watch", effect("withdraw", "guard-retreat"), purpose="safe")])
    scene(site, "18", "next-call", "A caller pulls the cord. Nothing sounds. Boots pound on the stairs.",
          [option("missed-call", *alarm)], req=needs("muffled", clear=["alarm"]), activation="entry")


# Each prize has a single physical record. These are visible prompts, separate from the
# private reveal text and values in the ledger. Checks with a failed roll do not expose it.
FINDS = {
    "harness": ("A farrier cuts the buckles off old traces. He eyes our provisions.", "sleight-of-hand"),
    "collar": ("A bright buckle flashes in the folds of a mastiff’s neck.", "sleight-of-hand"),
    "votive": ("There are small discs behind the offertory grille.", "sleight-of-hand"),
    "pan": ("A copper rim sticks out from under the kiln cart.", None),
    "whistle": ("Straw pokes out of an empty nest above the ledge.", None),
    "gown": ("Something furred hangs on the other side of the bath screen.", "sleight-of-hand"),
    "bath-armour": ("A loaded frame barely fits the bath doorway.", "strength"),
    "sight": ("Two screws hold a graduated strip to the gun.", None),
    "service": ("The table servants turn away from a fitted case.", "sleight-of-hand"),
    "sword": ("Konrad rests one hand on a silver hilt.", "combat"),
    "armour": ("A fluted harness hangs from the fitting stand.", "strength"),
    "lock": ("A cracked pistol grip sticks out of the shavings.", None),
    "pledges": ("A chest lies under the seal press.", "tinkering"),
    "type": ("The type box moves against the cage. A pin holds it to the counterweight.", None),
    "mace": ("A haft sticks out below the raised grille.", None),
    "stones": ("The clerk grips a signed packet in his writing hand.", None),
    "clasps": ("The harness seam beside the tally bulges.", None),
    "blades": ("The second upper coffer is packed with rolled cloth.", None),
    "samples": ("The third upper coffer has handles at both ends.", None),
    "tapestry": ("The first lower coffer smells of wet wool.", None),
    "pay": ("The second lower coffer carries the house seal.", "tinkering"),
    "pistols": ("A dry compartment lies beyond the powder. A loose wick would be enough.", None),
    "sump": ("Something glints below the still wheel.", None),
    "purse": ("A loop of mail hangs below the broken bridge.", None),
    "pavise": ("A painted shield leans against two braces.", None),
    "shells": ("The shells chime whenever we move.", None),
    "mirror": ("A brass mirror covers a round bore.", None),
    "amber": ("Two amber discs lie on the trader’s scale.", "sleight-of-hand"),
    "speaker": ("The speaker has set a hollow crown on the counter.", "sleight-of-hand"),
    "needle": ("The instructor shapes a finger with a golden point.", "sleight-of-hand"),
    "mail": ("A keeper folds a small shirt of copper links over one arm.", None),
    "jewels": ("A floating strap parts in fine cuts. A chain hangs below the surface.", None),
    "cast": ("The line of the grain runs underneath the cast. The roof sheds flakes.", "architecture"),
    "rings": ("A separate handprint is just deep enough to probe.", None),
    "ore": ("One loose vein gives a hollow note.", "strength"),
    "widow-rings": ("Gifts hang from collars pinned to the east handle.", None),
    "royal": ("A case teeters at the lip of the exposed shelf.", "strength"),
    "jewel": ("A single loose stone lies just beyond the dry balcony. The crown is rooted fast.", None),
}


def treasure(site):
    conditions = {
        "mace": needs("open-26-58"), "stones": needs("clerk-free"), "sump": needs("diverted"),
        "royal": needs("first-stop"), "jewel": needs(tools=["grappling-hook", "pole rope"]),
        "mail": needs(known="lukas"), "sight": needs(clear=["gun-manned"]),
        "cast": needs(tools=["crowbar pick", "pole spike-wooden"]),
        "service": needs("distracted"), "type": needs(clear=["ballast-missing"]),
    }
    for p in site["pickups"]:
        key = p["id"].removeprefix("rf-")
        if key == "badge":
            continue
        prompt, test = FINDS[key]
        take = pickup(key)
        if key == "sight":
            take.append(mark("sight-removed"))
        if key == "type":
            take.extend([mark("ballast-missing"), clear("lift-repaired")])
        if key == "sword":
            take.extend([mark("alarm"), clear("leaf-down")])
        if test == "combat":
            test = hostile("commander")
        elif test == "strength":
            test = difficulty("strength", 4)
        failure = [report("miss-" + key, "We had to leave it behind.")]
        if key == "cast":
            failure = [hurt("rockfall", "A plate of stone broke loose overhead.")]
        options = [option("recover-" + key, *take, req=conditions.get(key), turns=2 if key == "whistle" else 1,
                          check=test, fail=failure, purpose="treasure")]
        if key == "harness":
            options.append(option("pay-farrier", *take, req=needs(spend=["rations rations-iron-day"]), weight=12))
        if key == "collar":
            options.append(option("call-dogs", *take, req=needs(item="whistle"), weight=12))
        if key == "mail":
            options.append(option("show-nameplate", *take, req=needs(item="nameplate")))
        if key == "jewels":
            options.append(option("snatch-chain", *take, hurt("eels", "Glass eels cut through our sleeves."),
                                  weight=1, purpose="risk"))
        if key == "speaker":
            for lot in LOTS:
                options.append(option("trade-" + lot, effect("consume", lot), *take,
                                      req=needs(item=lot), weight=8))
        if key == "amber":
            options.append(option("trade-tools", *take, req=needs(spend=["specialists-tools"]), weight=8))
        requirement = needs(clear=["found-" + key])
        if key in {"royal", "sump", "mace", "stones", "service"}:
            requirement["set"] = conditions[key]["set"]
        scene(site, p["room"][3:], "find-" + key, prompt, options, req=requirement,
              purpose="treasure", weight=9 if key in {"pan", "whistle", "royal"} else 4)


LOTS = ("knot-mill", "knot-gate", "knot-garden", "knot-bed")


def portable(site, folder):
    inventory = table(folder, "portable")
    props = {
        "stair-key": ("a tooth on a wire", "One repaired tooth wobbles on its wire."),
        "wedges": ("a bag of wooden wedges", "A canvas bag hangs beside the kiln cart."),
        "pawl-kiln": ("a spare iron pawl", "A little iron tooth sticks out of the wedge bag."),
        "pawl-harness": ("a matching winch pawl", "A disused winch stands apart from the armour press."),
        "pawl-powder": ("the original brake pawl", "There is a greasy tooth under the lid of a dry box."),
        "watch-tally": ("a notched watch tally", "A wooden tally hangs from the weighing beam."),
        "signet": ("Konrad’s signet", "A seal ring lies in a tray of warm wax."),
        "nameplate": ("an engraved nameplate", "A brass nameplate swings from the east handle."),
        "drummer": ("a live drummer under a lid", "A lid rises a finger’s width with each beat."),
        "merchant-tally": ("a stamped merchant’s tally", "A strip of stamped wood lies on the upper lid."),
        "cloth": ("a white flag", "A strip of white cloth hangs from a short pole."),
        "salt": ("a handful of salt", "White crystals have built up on the rim of the tank."),
        "muster": ("the original muster roll", "One roll under the press has the seal of the chapter."),
        "knot-mill": ("the mill reject", "One warm lump has rolled clear of the teeth."),
        "knot-gate": ("a warm knot in wicker", "The wicker basket trembles with a steady beat."),
        "knot-garden": ("a thick garden knot", "One thick knot pulses just above the bed."),
        "knot-bed": ("a planted knot", "A white lump stirs among the roots of the nearest bed."),
    }
    for key, (name, prompt) in props.items():
        room = inventory[key]["source"].split(",")[0]
        site["pickups"].append(dict(id=rf(key), room=rf(room), name=name, silver=0, kind="equipment",
                                    hidden=True, load="bundle" if key in (*LOTS, "drummer") else "pocket"))
        scene(site, room, "fetch-" + key, prompt, [option("lift-" + key, *pickup(key))],
              req=needs(clear=["found-" + key]), weight=3)


def business(site):
    site["cues"].extend([
        cue("lukas", "Lukas said the keeper at the listening beds owed him a shirt of copper mail. "
            "He tapped out the shutter knock with his free hand."),
        cue("terms", "Free the dog and clear the chain. Secure the grille or mend the deck. "
            "With leave we may take merchant goods, never the relief pay."),
        cue("refusal", "The bench refused us leave. The usher said to ask at the afternoon hearing."),
        cue("sedge", "Sedge tapped three times. Reed is buckled to the cell wall. "
            "Thimble will hear us out under a covered lamp at night."),
    ])
    scene(site, "01", "ordinary-hours", "Wheels rumble across the bridge above.",
          [option("check-bridge", mark("leaf-down"))], activation="entry",
          req=needs(clear=["alarm", "leaf-down"]), light=False)
    for room, watch, key, words, effects in [
        ("01", "morning", "cart", "The morning bread cart takes visitors past the porters.", []),
        ("10", "morning", "bath", "Veit is helping a bather. He works in the infirmary at other hours.", [witness("veit")]),
        ("24", "morning", "inspection", "A morning inspector tests the cage. The brake needs a pawl.", []),
        ("15", "afternoon", "chapter", "Leonhard is reading the charter to the afternoon chapter.", []),
        ("12", "afternoon", "crew", "The afternoon gun crew have their hands on the carriage.", [mark("gun-manned")]),
        ("13", "evening", "count", "The evening count drowns out our steps. The table turns toward the reader.",
         [mark("distracted")]),
        ("35", "evening", "mill", "Leonhard has gone upstairs for the evening count.", []),
        ("30", "night", "lamp", "Thimble opens a covered lamp. The meeting takes place at night.", [mark("welcome")]),
        ("31", "night", "reinforced", "At night the upper watch comes down to reinforce the crossing.", [mark("reinforced")]),
    ]:
        scene(site, room, "shift-" + key, words, [option("notice-" + key, *effects)],
              req=needs(watch=watch), activation="entry")
    for watch in ("afternoon", "evening", "night"):
        scene(site, "23", "veit-" + watch, "Veit changes a dressing. He spends mornings at the baths.",
              [option("help-veit", mark("goodwill"), witness("veit"), turns=1)], req=needs(watch=watch))
    scene(site, "08", "winch", "A windlass holds the chains of the raised leaf.",
          [option("lower", mark("leaf-down"), report("lower", "The drawleaf settled into its bed."), turns=1)],
          req=needs(clear=["leaf-down"]), weight=12)
    scene(site, "12", "gun", "The gun is trained on the lower crossing.", [
        option("secure", mark("gun-safe"), clear("gun-manned"), check="tinkering", turns=1,
               fail=[report("jam", "The catch would not move.")]),
        option("jam", mark("gun-safe"), clear("gun-manned"), req=needs(spend=["spike-iron"]), turns=1)],
        req=needs(clear=["gun-safe"]))
    scene(site, "24", "restore-ballast", "The light side of the windlass hangs above the floor.", [
        option("refit-type", effect("bind", "type"), clear("ballast-missing"), req=needs(item="type"))],
        req=needs("ballast-missing"))
    scene(site, "24", "restart", "The pawl and counterweight are in place.",
          [option("test-cage", mark("lift-repaired"), turns=1)],
          req=needs("pawl-fitted", clear=["ballast-missing", "lift-repaired"]))
    scene(site, "17", "hearing", "An usher holds out a hand for our petition.", [
        option("ask-bench", mark("leave"), witness("terms"), req=needs(watch="afternoon", clear=["alarm"]),
               check=difficulty("leadership", 5), fail=[witness("refusal")], weight=18),
        option("show-muster", mark("leave"), witness("terms"), req=needs(item="muster"), weight=14),
        option("ask-usher", mark("leave"), witness("terms"), req=needs(clear=["alarm"]),
               check=difficulty("leadership", 2), fail=[witness("refusal")]),
        option("denied", witness("refusal"), weight=1)], activation="entry")
    scene(site, "13", "petition-hall", "A brother asks whether we came for the baggage.",
          [option("agree", mark("leave"), witness("terms"))], req=needs(clear=["alarm", "leave"]))
    scene(site, "18", "cords", "The greasy cord runs toward the kitchens. The waxed one goes to the watch.",
          [option("cook", mark("distracted"), report("cook", "The servants turned to the kitchen door.")),
           option("relief", mark("distracted"), report("relief", "The watch came up to check the gallery.")),
           option("raise-alarm", mark("alarm"), clear("leaf-down"), weight=1, purpose="risk")],
          req=needs("found-badge", clear=["muffled"]))
    scene(site, "25", "reed", "A prisoner twists to show the buckles behind his back.", [
        option("free-reed", mark("reed-free"), mark("welcome"),
               report("three-taps", "We laid our weapons down and freed Reed. Three taps came back."), turns=1),
        option("back-off", purpose="safe", weight=1)], req=needs(clear=["reed-free"]))
    scene(site, "27", "clerk", "The clerk’s writing hand is trapped under a shelf.",
          [option("lift", mark("clerk-free"), witness("lukas"), witness("charter"), turns=1, check=difficulty("strength", 4)),
           option("lever", mark("clerk-free"), witness("lukas"), witness("charter"), req=needs(tools=["crowbar pole"]))],
          req=needs(clear=["clerk-free"]))
    scene(site, "29", "raider", "A raider at the listening floor holds a finger to his lips.", [
        option("tap-three", witness("sedge"), mark("welcome")),
        option("water", witness("sedge"), mark("welcome"), req=needs(tools=["waterskin"])),
        option("ignore", report("gone", "The raider slipped under the towpath."))],
        req=needs(clear=["dog-free"]), activation="entry")
    scene(site, "29", "hound", "A chain tautens across the boards as the dog pulls away.", [
        option("unhook", mark("dog-free"), report("freed", "The dog ran. The chain still crossed the floor.")),
        option("leave-dog", weight=1)], req=needs(clear=["dog-free"]))
    scene(site, "29", "chain", "The loose chain catches the handles of the coffers.",
          [option("coil", mark("chain-clear"), report("coil", "We coiled the chain clear of the freight."), turns=1)],
          req=needs("dog-free", clear=["chain-clear"]))
    for repair in ("wedged", "deck-repaired"):
        scene(site, "08", "proof-" + repair, "The sentry asks what we brought back from the baggage room.",
              [option("show-proof", report("salvage", "The sentry accepted the stamped tally and our work."),
                      mark("salvage"), req=needs(item="merchant-tally"))],
              activation="entry", req=needs("leave", "chain-clear", repair, clear=["salvage"], item="cloth"))
    scene(site, "30", "exchange", "Thimble gestures at the covered pot.", [
        option("offer-drummer", effect("consume", "drummer"), mark("welcome"),
               report("escort", "Thimble took the drummer and sent a guide."), req=needs(item="drummer"))])
    scene(site, "58", "grille-lever", "The grille sits in deep grooves. There is a place for a wedge.",
          [option("prop-grille", mark("wedged"), mark("open-26-58"), effect("consume", "wedges"),
                  req=needs(item="wedges"))], req=needs(clear=["wedged"]))
    scene(site, "34", "deck", "A pin lies beside the fallen section of the deck.",
          [option("repair", mark("deck-repaired"), mark("open-30-34"), turns=2,
                  req=needs(tools=["crowbar block-and-tackle", "mallet war-hammer"]))],
          req=needs(clear=["deck-repaired"]))
    scene(site, "33", "wheel", "A bypass cock sits beside the turning wheel.",
          [option("divert", mark("diverted"), clear("pump-primed"),
                  report("dry", "The sump drained. The pump feed ran dry."), turns=1)],
          req=needs(clear=["diverted"]))
    scene(site, "33", "feed", "Water is running past the feed.",
          [option("restore", clear("diverted"), turns=1)], req=needs("diverted"))
    scene(site, "46", "shift-relief", "The keeper and the sentry exchange places at the handles.",
          [option("witness-shift", mark("pump-primed"),
                  report("shift-over", "They had kept a full watch together. The feed held."))],
          activation="entry", req=needs("joint-complete", clear=["diverted"]))
    scene(site, "46", "joint-watch", "Two empty stools stand at the pump.",
          [option("arrange", report("joint", "We arranged for the keeper and sentry to take a watch together."),
                  mark("joint-arranged"), turns=1)],
          req=needs("keeper-willing", "sentry-willing", clear=["joint-arranged", "diverted"]))
    scene(site, "16", "ask-konrad", "Konrad asks who stood the last watch at the pump.",
          [option("offer-relief", mark("consent"), report("consent", "Konrad agreed to walk with us to court."),
                  check=difficulty("leadership", 4), fail=[report("refusal-house", "Konrad declined the escort.")])],
          req=needs("joint-complete", known="charter", clear=["found-sword", "alarm", "handover"]))
    for landing in ("15", "54"):
        scene(site, landing, "escort-" + landing, "Konrad takes his place beside us.",
              [option("escort", mark("escort-stair"))], activation="entry", req=needs("consent"))
    scene(site, "13", "escort", "Konrad asks for a hearing.",
          [option("through-hall", mark("escort-hall"))], activation="entry", req=needs("escort-stair"))
    scene(site, "17", "handover-offer", "The clerk calls on Konrad to speak for himself.",
          [option("hear", mark("handover"), report("handover", "Konrad handed over the watch in person."))],
          req=needs("escort-hall", "consent", clear=["alarm", "found-sword", "handover"]), activation="entry")
    scene(site, "46", "pump", "There is a grip at either end of the axle.",
          [option("prime", mark("pump-primed"), report("primed", "The water fell below the sill."), turns=1)],
          req=needs(min_mobile=2, clear=["diverted", "pump-primed"]), weight=10)
    for room in ("33", "46"):
        scene(site, room, "treadle-" + room, "Two wet soles cling to the treadle.", [
            option("salt", effect("consume", "salt"), mark("wife-gone"), req=needs(item="salt")),
            option("kick", mark("wife-gone"), check=difficulty("strength", 4),
                   fail=[hurt("treadle", "The treadle caught a boot.")])], req=needs(clear=["wife-gone"]))
    for room in ("28", "31"):
        scene(site, room, "beggar-" + room, "A breastplate inches toward our sacks.",
              [option("yield-pack", mark("beggar-gone"), req=needs(spend=["backpack sack"])),
               option("drive-off", mark("beggar-gone"), check=difficulty("strength", 4),
                      fail=[hurt("beggar", "The scavenger struck with the rim of the plate.")])],
              req=needs(clear=["beggar-gone"]))


def observations(site, graph):
    # Observations are local evidence only. A map link is never granted here.
    glimpses = {
        ("04", "49"): "The sentry and the dogs have the bridge in full view. The gate hides the court.",
        ("49", "06"): "Water winked under the lime cart. The culvert runs back under the work yard.",
        ("12", "28"): "The gun covers the bend below. A bench cuts a blind strip along one wall.",
        ("18", "13"): "We could see the tables and the comings and goings at the hall doors.",
        ("57", "09"): "A pebble dropped between the bars struck the ledge below.",
        ("64", "43"): "We heard an answering whistle through the grille.",
        ("61", "38"): "We could count the baskets by the creaking of their ropes.",
        ("40", "48"): "Through the tube we saw mouths moving under water.",
        ("66", "47"): "A pulse ran under the tiles and stopped.",
        ("53", "08"): "The mirror caught boots at the stair head. We could see no farther.",
        ("50", "49"): "The wheels of a laden wagon made the whole shed shake.",
        ("60", "30"): "The poles creaked twice as the flags went up.",
    }
    require(glimpses.keys() == {(o["origin"], o["target"]) for o in graph["observations"]},
            "Observation sources")
    for row in graph["observations"]:
        a, b = row["origin"], row["target"]
        key = "observe-" + a
        site["cues"].append(cue(key, glimpses[(a, b)]))
        scene(site, a, "watch-" + a, next(r["cue"]["text"] for r in site["rooms"] if r["id"] == rf(a)),
              [option("watch", witness(key), turns=1)], weight=1,
              req=needs("first-stop") if a == "66" else None)
    # place-loose transfers the existing claim to the room before move-item relocates it.
    drops = []
    for p in site["pickups"]:
        if p["load"] == "pocket":
            key = p["id"][3:]
            drops.append(option("drop-" + key, effect("place-loose", key),
                                effect("move-item", key, value=rf("09")),
                                report("drop", "We slipped it through the bars onto the ledge below."),
                                req=needs(item=key)))
    scene(site, "57", "grille-drop", "The bars are wide enough for a small parcel.", drops,
          req=needs(known="observe-57"), weight=1)


def testimony(site):
    site["cues"].extend([
        cue("veit", "Veit told us to greet the older porter with dry hands. "
            "Lukas, the clerk, was caught under the docket shelves below the court."),
        cue("charter", "The charter calls for willing relief at the pump. "
            "Konrad must hand over in person before the court. His seal alone will not do."),
        cue("living", "We heard the same answer twice. Each knot is alive. A cutting can leave it alive, too."),
        cue("separation", "The mouths moved together until the salt touched one tongue. "
            "That man went on chewing by himself."),
    ])
    for place, key, prompt in [
        ("15", "charter", "A later hand has corrected the minutes in the margin."),
        ("21", "charter", "The same clause appears on both rolls under the press."),
        ("19", "separation", "A diagram of a tongue is stitched into a pillowcase."),
        ("42", "separation", "The instructor places salt on one of two moving tongues."),
    ]:
        scene(site, place, "study-" + place, prompt, [option("study", witness(key), turns=1)])
    responses = {
        "07": "The drummer copied the rhythm of our fingers.",
        "35": "The reject repeated every tap on the mill frame.",
        "39": "The garden answered our tapping through the roots.",
        "43": "Something under the bed repeated the beat of our knuckles.",
    }
    for room, words in responses.items():
        key = "beat-" + room
        site["cues"].append(cue(key, words))
        # Compare with an independent, delivered or personally witnessed response.
        compare = [option("compare-" + other, witness("living"), req=needs(known="beat-" + other))
                   for other in responses if other != room]
        stage(site, "compare-" + room, compare)
        lot = {"07": "drummer", "35": "knot-mill", "39": "knot-garden", "43": "knot-bed"}[room]
        scene(site, room, "tap-" + room, "A quiet beat continues after we stop walking.",
              [option("tap", witness(key), then="compare-" + room)], req=needs(clear=["found-" + lot]))
    for lot in LOTS:
        scene(site, "39", "plant-" + lot, "An empty hollow lies between the warm roots.", [
            option("plant", effect("bind", lot), mark("welcome"), mark("returned-knot"),
                   report("return-knot", "The roots closed over the knot. The keepers let us pass."), turns=1)],
            req=needs(item=lot, known="living"))
    scene(site, "41", "volunteer", "A keeper rests both hands on the scales.",
          [option("ask-keeper", mark("keeper-willing"),
                  report("volunteer", "The keeper agreed to work the far handle if we found a partner."))],
          req=needs("returned-knot", clear=["keeper-willing"], known="charter"))
    scene(site, "36", "volunteer-house", "A tired sentry is reading the relief list.",
          [option("ask-sentry", mark("sentry-willing"),
                  report("sentry", "The sentry offered to take the Order’s side of the pump."))],
          req=needs(clear=["alarm", "sentry-willing"], known="charter"))


def wandering(site):
    profiles = {
        "road": [("horse", "A laundry horse bolts. A hand reaches out of the basket and grips the harness.")],
        "service": [("attendant", "An attendant tries to haul a sleeping man out of a scalding bath.")],
        "upper": [("memory", "A man pats his purse. He remembers the theft. The purse is still there."),
                  ("armour-cart", "An empty harness rolls down the stairs. A skull in a basket calls directions.")],
        "works": [("rope", "Two men hold a rope across the cut. Someone below is shouting."),
                  ("blue-smoke", "Blue smoke pours down the stairs. It smells of burnt felt.")],
        "below": [("crabs", "A ceramic shell creeps toward a warm sack on dozens of tiny claws."),
                  ("cutters", "A cutting party offers to carry our wounded until a basket comes back.")],
        "water": [("teeth", "We heard our own teeth close. A handprint appeared on the dry side of the glass.")],
    }
    for room in site["rooms"]:
        number = int(room["id"][3:])
        if number >= 50:
            continue
        zone = ("road" if number <= 6 or number in (8, 49) else "service" if number in (7, 9, 10, 11, 23, 24)
                else "upper" if number < 25 else "works" if number <= 36 else "below" if number <= 43 else "water")
        room["wandering"] = rf("wander-" + zone)
    for zone, entries in profiles.items():
        results = []
        for key, text in entries:
            options = [option("let-pass", purpose="safe"), option("watch", turns=1)]
            if key in {"horse", "attendant", "rope"}:
                options.append(option("help", mark("goodwill"), turns=1))
            results.append(dict(id=rf("visitor-" + key), weight=1, cue=cue("visitor-" + key + "-cue", text),
                                stage=rf("meet-" + key), once=True))
            stage(site, "meet-" + key, options)
        site["wandering"].append(dict(id=rf("wander-" + zone), results=results))


def author(site, graph, folder):
    visits = {"leave", "first-stop", "pump-primed", "welcome", "distracted", "reinforced",
              "gun-manned", "salvage", "consent", "escort-stair", "escort-hall"}
    for key, name, hd, stamina, wounds, armour, morale in [
        ("guard", "a fed brother behind a broken shield", 2, 0, 9, 2, 11),
        ("lantern-guard", "a living watchman with a lantern", 1, 2, 4, 1, 7),
        ("commander", "Konrad with a silver-hilted sword", 4, 4, 12, 3, 10),
    ]:
        site["opponents"].append(dict(id=rf(key), name=name, hit_dice=hd, stamina=stamina,
                                      wounds=wounds, defence=1, armour=armour, damage_die=6,
                                      morale=morale, sleep_immune=key == "guard", persistent=True))
    gates(site, graph, visits)
    business(site)
    bell(site)
    final_pool(site)
    treasure(site)
    portable(site, folder)
    observations(site, graph)
    testimony(site)
    wandering(site)
    # The first lit arrival logs a room ID. Use actual DungeonCue subjects for later orders.
    leads = {
        "06": "find-pan", "10": "shift-bath", "12": "gun", "17": "hearing", "18": "bell",
        "24": "find-type", "25": "reed", "27": "clerk", "29": "hound", "30": "shift-lamp",
        "33": "wheel", "35": "tap-35", "46": "pump", "47": "stop",
    }
    for room, subject in leads.items():
        row = next(r for r in site["rooms"] if r["id"] == rf(room))
        site["objectives"].append(dict(id=rf("visit-" + room), name=row["name"], room=rf(room),
                                       cue=rf(subject + "-cue")))
    flags(site, visits)


def validate(site, graph):
    """Check joins that a generic pointcrawl validator cannot infer."""
    edges = {row["id"]: row for row in site["edges"]}
    stages = {row["id"]: row["options"] for row in site["stages"]}
    items = {p["id"]: p for p in site["pickups"]}
    require(len(items) == len(site["pickups"]) and len(stages) == len(site["stages"]), "Repeated ID")
    require(site["approach"]["to"] == "rf-01" and len(edges) == 91, "Site boundary")
    for e in graph["edges"]:
        edge = edges[rf(e["id"])]
        require((edge["from"], edge["to"]) == (rf(e["a"]), rf(e["b"])), e["id"])
        require(edge["freight"] == e["bulky_load_or_carried_person"], e["id"])
        if e["access"] != "open":
            gate = edge["inward_flag"]
            options = stages[rf("cross-" + e["id"])]
            openings = [o for o in options if effect("set-flag", gate[3:]) in o["result"]["effects"]]
            require(openings, f"No opening for {e['id']}")
            if e.get("rig_from"):
                require(all(o["requires"]["at_room"] == rf(e["rig_from"]) for o in openings), e["id"])
            if e["access"] == "concealed":
                require(edge["concealed"] and edge["outward_flag"] == gate, e["id"])
    checks = {t["stage"]: t for t in site["triggers"]}
    for trigger in site["triggers"]:
        require(trigger["stage"] in stages, trigger["id"])
    options = [o for group in stages.values() for o in group]
    requirements = [r["requires"] for r in site["triggers"] + options if "requires" in r]
    references = {r["item"] for r in requirements if "item" in r}
    require(references <= items.keys(), "Unknown task object")
    require(all(p["silver"] or p["kind"] == "equipment" and p["id"] in references
                for p in items.values()), "Unusable portable item")
    flags = set(site["flags"] + site["visit_flags"])
    require(all(set(r["set"] + r["clear"]) <= flags for r in requirements), "Undeclared flag")
    require("rf-authorized" in site["visit_flags"] and "rf-authorized" not in site["flags"],
            "Authority must expire on return")
    require("rf-first-stop" in site["visit_flags"], "Stop should reset on return")
    seen = set()
    release = []
    for key, group in stages.items():
        for o in group:
            for outcome_key in ("result", "failure"):
                result = o.get(outcome_key, {})
                require(result.get("next") not in {"rf-cap", "rf-pin"}, "Bypass of final gate")
                for e in result.get("effects", []):
                    if e["kind"] == "take":
                        require(effect("expose", e["id"][3:]) in result["effects"], "Hidden take")
                        seen.add(e["id"])
                    if e["kind"] != "set-flag":
                        continue
                    require(e["id"] != "rf-authorized", "In-dungeon authority")
                    if e["id"] in {"rf-cap-off", "rf-released"}:
                        trigger = checks[key]
                        required = set(trigger["requires"]["set"])
                        require(trigger["activation"] == "optional" and trigger["location"] == "rf-47"
                                and {"rf-authorized", "rf-first-stop"} <= required, "Unsafe drain")
                        if e["id"] == "rf-released":
                            require("rf-cap-off" in required, "Missing cap")
                            release.append((key, o["id"], outcome_key))
    require(release == [("rf-pin", "rf-draw-pin", "result")], "Final pin")
    require(seen == items.keys(), f"Unobtainable objects {items.keys() - seen}")
    require(stages["rf-crossing"][0]["check"] == difficulty("chance", 3), "Bell gust")
    require(len([o for o in stages["rf-bell"] if o.get("check", {}).get("kind") == "tinkering"]) == 1,
            "Bell substitution")


if __name__ == "__main__":
    main()
