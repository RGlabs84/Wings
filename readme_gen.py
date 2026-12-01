"""Generated blocks for README.src.md (called by libs-Tools/readme-forge/forge_readme.py).

Every tier number, recipe, skill curve and setting default on the store page is read from ModConfig.cs, so the page
shows what the DLL ships with. Anything this file cannot read, or does not know a name for, stops the forge.

NOT read from the code: the in-game formulas (how skill and quality scale a stat) in FlightController.cs,
FlyingSkill.cs and ModConfig.GetStats. If those change, change flight_rows() and upgrade_bonus() below.
The highest level of each vanilla bench (STATION) is game data.
"""
import os
import re
from decimal import Decimal, ROUND_HALF_UP

HERE = os.path.dirname(os.path.abspath(__file__))

# What each rune seals on this page (the rune legend's last column).
RUNE_SEALS = {
    "ᛖ": "the name: wings that carry you",
    "ᛞ": "what is new",
    "ᚾ": "what you need to know first",
    "ᚱ": "flight",
    "ᛒ": "the five tiers",
    "ᛊ": "the Valkyrie Flight skill",
    "ᚨ": "the logbook",
    "ᛜ": "back or trinket",
    "ᛉ": "the server's authority",
    "ᛃ": "the ledger of numbers",
    "ᚠ": "the toolbox",
    "ᚷ": "multiplayer",
    "ᛗ": "other mods",
    "ᛚ": "the settings",
    "ᛟ": "the credits",
}

# config section -> (icon, name on the page), in ladder order
TIERS = [
    ("1a. Trainer Wings", "🟡", "Trainer"),
    ("2. Crude Wings", "🟢", "Crude"),
    ("3. Troll Wings", "🔵", "Troll"),
    ("4. Lox Wings", "⚪", "Lox"),
    ("5. Dragon Wings", "🟣", "Dragon"),
]

ITEMS = {
    "BronzeNails": "Bronze Nails", "DeerHide": "Deer Hide", "LeatherScraps": "Leather Scraps", "TrollHide": "Troll Hide",
    "Feathers": "Feathers", "Wood": "Wood", "IronNails": "Iron Nails", "Silver": "Silver", "LoxPelt": "Lox Pelt",
    "LinenThread": "Linen Thread", "Eitr": "Eitr", "ScaleHide": "Scale Hide", "DragonTear": "Dragon Tear",
}
# station prefab -> (name, highest level)
STATION = {"piece_workbench": ("Workbench", 5), "forge": ("Forge", 7), "piece_magetable": ("Galdr Table", 4)}

# What each setting does, in a store page's words. A setting in the code with no line here stops the forge.
TIER_BLURBS = {
    "FlightCeiling": "ceiling at skill 100",
    "GlideSpeed": "horizontal glide speed",
    "FlapForce": "lift per flap",
    "FlapStaminaCost": "stamina per flap",
    "MinSkillToFlap": "skill needed to flap",
    "SkillXpMultiplier": "skill XP rate on this pair",
    "CraftingStation": "which bench",
    "MinStationLevel": "bench level to craft",
    "CraftingRequirements": "recipe",
    "UpgradeRequirements": "cost per quality level",
    "Armor": "armour at quality 1",
    "ArmorPerLevel": "armour per quality level",
    "Weight": "carry weight",
    "MaxDurability": "durability",
    "DamageModifiers": "resistances",
    "JumpStaminaModifier": "jump stamina while worn",
    "RunStaminaModifier": "run stamina while worn",
    "SneakStaminaModifier": "sneak stamina while worn",
    "EitrRegenModifier": "eitr regeneration while worn",
}
BLURBS = {
    "LockConfiguration": "only admins change synced settings",
    "EnableMod": "the whole mod on or off",
    "GlobalWingSpan": "size of the drawn wings",
    "BaseGlideSinkRate": "sink speed of a level 0 glide",
    "MaxDiveSpeed": "speed of a full dive",
    "XpPerFlap": "skill XP per flap",
    "XpPerGlideSecond": "skill XP per second gliding",
    "RestoreLostSkillLevels": "hand back a recorded lost level",
    "StaminaReductionAtMax": "stamina saved at skill 100",
    "FlapPowerBonusAtMax": "extra lift at skill 100",
    "GlideSinkReductionAtMax": "slower sinking at skill 100",
    "GlideSpeedBonusAtMax": "extra glide speed at skill 100",
    "CeilingAtNovice": "share of the ceiling at skill 0",
    "EnableFlightLog": "keep your logbook",
    "PublishFlightStats": "send or export flight statistics",
    "FlightStatsExportFolder": "where the server writes them",
    "FlightStatsWriteIntervalSeconds": "how often the server writes",
    "FlightStatsReportIntervalSeconds": "how often you report",
    "MaxQuality": "highest upgrade level (1 = no upgrades)",
    "CeilingBonusPerLevel": "ceiling per quality level",
    "GlideSpeedBonusPerLevel": "glide speed per quality level",
    "FlapForceBonusPerLevel": "lift per quality level",
    "FlapStaminaReductionPerLevel": "stamina saved per quality level",
    "WingsSlot": "which slot the wings may use",
    "PreferredWingsSlot": "your slot, when the server lets you choose",
    "AlternateSlotKey": "hold to use the other slot",
}


def _config():
    with open(os.path.join(HERE, "ModConfig.cs"), encoding="utf-8-sig") as fh:
        return fh.read()


def _value(token):
    token = token.strip()
    if token.startswith('"'):
        return token[1:-1]
    if re.fullmatch(r"-?\d+(\.\d+)?f?", token):
        return token.rstrip("f")
    return token


def _tiers():
    """{section: {named BindTier argument: value}} read from ModConfig.cs."""
    found = {}
    for section, body in re.findall(r'= BindTier\("([^"]+)",(.*?)ranges:', _config(), re.S):
        found[section] = {k: _value(v) for k, v in re.findall(r'(\w+): ("(?:[^"\\]|\\.)*"|-?[\d.]+f?)', body)}
    if set(found) != {t[0] for t in TIERS}:
        raise SystemExit(f"readme_gen: tiers in ModConfig.cs are {sorted(found)}, this file knows {[t[0] for t in TIERS]}")
    return found


def _settings():
    """[(section, key, default, synced)] for every single (non-tier) Bind in ModConfig.cs, in file order."""
    rows = []
    pattern = re.compile(r'Bind\("(\d+\.[^"]+)",\s*"(\w+)",\s*(new KeyboardShortcut\(KeyCode\.\w+\)|"[^"]*"|[\w.\-]+)(.*?);\s*\n', re.S)
    for section, key, default, rest in pattern.findall(_config()):
        shortcut = re.match(r"new KeyboardShortcut\(KeyCode\.(\w+)\)", default)
        if shortcut:
            shown = shortcut.group(1)
        elif default in ("true", "false"):
            shown = "on" if default == "true" else "off"
        elif "." in default and not re.match(r"-?\d", default):
            shown = default.split(".")[-1]
        else:
            shown = _value(default) or "empty"
        rows.append((section, key, shown, "synced: false" not in rest))
    if {r[1] for r in rows} != set(BLURBS):
        missing = sorted({r[1] for r in rows} ^ set(BLURBS))
        raise SystemExit(f"readme_gen: settings and BLURBS disagree: {missing}")
    return rows


def _default(key):
    for _, k, value, _ in _settings():
        if k == key:
            return Decimal(value)
    raise SystemExit(f"readme_gen: no setting {key}")


def _num(value, places=0):
    q = Decimal(1).scaleb(-places)
    text = f"{Decimal(value).quantize(q, rounding=ROUND_HALF_UP):f}"
    return text.rstrip("0").rstrip(".") if "." in text else text


def _pct(fraction):
    return _num(Decimal(fraction) * 100)


def _items(text):
    out = []
    for entry in text.split(","):
        name, amount = entry.split(":")
        if name not in ITEMS:
            raise SystemExit(f"readme_gen: no page name for item {name!r}")
        label = ITEMS[name]
        if name == "DragonTear" and int(amount) != 1:
            label += "s"
        out.append((label, int(amount)))
    return out


def _station(t):
    if t["station"] not in STATION:
        raise SystemExit(f"readme_gen: no page name for station {t['station']!r}")
    return STATION[t["station"]]


def _skill_needed(t):
    return "—" if Decimal(t["minSkill"]) == 0 else f"**{_num(t['minSkill'])}**"


def hud(forge):
    tiers = _tiers()
    top = tiers[TIERS[-1][0]]
    trainer = tiers[TIERS[0][0]]
    return "\n".join([
        f"| 🪽 **{len(TIERS)} tiers** | 🎓 **×{_num(trainer['xpMultiplier'], 1)} XP** | 🏔️ **{_num(top['ceiling'])}m** | 🔒 **Locked** |",
        "|:-:|:-:|:-:|:-:|",
        "| Meadows to Mistlands | on Trainer Wings | a master's sky | the server sets rules |",
    ])


def newin(forge):
    tiers = _tiers()
    t, c = tiers["1a. Trainer Wings"], tiers["2. Crude Wings"]
    recipe = ", ".join(f"{n} {name}" for name, n in _items(t["craft"]))
    return "\n".join([
        "| You | It |",
        "|---|---|",
        f"| 🟡 **craft Trainer Wings** | {recipe}, at a level {t['stationLevel']} {_station(t)[0].lower()} |",
        "| 🪽 **flap them** | no Valkyrie Flight needed |",
        f"| 🎓 **fly them** | earns the skill **×{_num(t['xpMultiplier'], 1)}** as fast |",
        f"| 🟢 **wear Crude Wings** | stronger than before, **{_num(c['stamina'])}** stamina a flap, Flight **{_num(c['minSkill'])}** to flap |",
    ])


def ladder(forge):
    tiers = _tiers()
    out = ["| Wings | Bench | Flap needs | Armour (q1 → q4) |", "|---|---|---|---|"]
    top_quality = int(_default("MaxQuality"))
    for section, icon, name in TIERS:
        t = tiers[section]
        top = Decimal(t["armor"]) + Decimal(t["armorPerLevel"]) * (top_quality - 1)
        out.append(f"| {icon} **{name}** | {_station(t)[0]} {t['stationLevel']} | {_skill_needed(t)} | "
                   f"{_num(t['armor'])} → **{_num(top)}** |")
    return "\n".join(out)


def recipes(forge):
    tiers = _tiers()
    steps = sum(range(1, int(_default("MaxQuality"))))
    out = ["| Wings | Craft | Each quality level | All upgrades together |", "|---|---|---|---|"]
    for section, icon, name in TIERS:
        t = tiers[section]
        craft = ", ".join(f"{n} {item}" for item, n in _items(t["craft"]))
        per = ", ".join(f"{n} {item}" for item, n in _items(t["upgrade"]))
        total = " / ".join(str(n * steps) for _, n in _items(t["upgrade"]))
        out.append(f"| {icon} {name} | {craft} | {per} | {total} |")
    return "\n".join(out)


def benches(forge):
    tiers = _tiers()
    q = int(_default("MaxQuality"))
    out = []
    for section, _, name in TIERS:
        t = tiers[section]
        bench, highest = _station(t)
        need = int(t["stationLevel"]) + q - 1
        if need > highest:
            raise SystemExit(f"readme_gen: {name} needs {bench} {need} at quality {q}, the bench stops at {highest}")
        out.append(f"{name} {bench} **{need}**")
    return " · ".join(out)


def flight_rows(forge):
    tiers = _tiers()
    ceiling_floor = _default("CeilingAtNovice")
    stamina_cut = _default("StaminaReductionAtMax")
    flap_bonus = _default("FlapPowerBonusAtMax")
    speed_bonus = _default("GlideSpeedBonusAtMax")
    out = ["| Wings | Ceiling | Glide speed | Flap lift | Stamina a flap |", "|---|---|---|---|---|"]
    for section, icon, name in TIERS:
        t = tiers[section]
        ceiling, glide = Decimal(t["ceiling"]), Decimal(t["glide"])
        flap, stamina = Decimal(t["flap"]), Decimal(t["stamina"])
        out.append(f"| {icon} {name} | {_num(ceiling * ceiling_floor)}m → **{_num(ceiling)}m** "
                   f"| {_num(glide, 1)} → **{_num(glide * (1 + speed_bonus), 1)}** "
                   f"| {_num(flap, 1)} → **{_num(flap * (1 + flap_bonus), 1)}** "
                   f"| {_num(stamina, 1)} → **{_num(stamina * (1 - stamina_cut), 1)}** |")
    return "\n".join(out)


def upgrade_bonus(forge):
    levels = _default("MaxQuality") - 1
    return (f"**+{_pct(_default('CeilingBonusPerLevel') * levels)}% ceiling, "
            f"+{_pct(_default('GlideSpeedBonusPerLevel') * levels)}% glide speed, "
            f"+{_pct(_default('FlapForceBonusPerLevel') * levels)}% lift and "
            f"−{_pct(_default('FlapStaminaReductionPerLevel') * levels)}% stamina a flap**")


def skill(forge):
    sink = _default("BaseGlideSinkRate")
    cut = _default("GlideSinkReductionAtMax")
    return "\n".join([
        "| At skill 100 | You get |",
        "|---|---|",
        f"| 💨 **flap stamina** | −{_pct(_default('StaminaReductionAtMax'))}% |",
        f"| 🪽 **flap lift** | +{_pct(_default('FlapPowerBonusAtMax'))}% |",
        f"| 🪂 **glide sink** | −{_pct(cut)}% ({_num(sink, 1)} → {_num(sink * (1 - cut), 1)} m/s) |",
        f"| ⚡ **glide speed** | +{_pct(_default('GlideSpeedBonusAtMax'))}% |",
        f"| 🏔️ **ceiling** | all of it, up from {_pct(_default('CeilingAtNovice'))}% at level 0 |",
    ])


def xp(forge):
    trainer = _tiers()["1a. Trainer Wings"]
    return (f"{_num(_default('XpPerFlap'), 2)} XP a flap and {_num(_default('XpPerGlideSecond'), 2)} XP a second "
            f"on the glide, **×{_num(trainer['xpMultiplier'], 1)} on Trainer Wings**")


def perks(forge):
    tiers = _tiers()
    out = ["| Wings | Resists | Jump | Run | Sneak | Eitr regen |", "|---|---|---|---|---|---|"]
    for section, icon, name in TIERS:
        t = tiers[section]
        resists = []
        for entry in filter(None, t["damageModifiers"].split(",")):
            kind, level = entry.split(":")
            resists.append(f"{kind.lower()}: {re.sub(r'(?<!^)(?=[A-Z])', ' ', level).lower()}")
        cells = []
        for key, higher_is_better in (("jump", False), ("run", False), ("sneak", False), ("eitr", True)):
            delta = int(round(Decimal(t[key]) * 100))
            if delta == 0:
                cells.append("⬜")
                continue
            favour = delta if higher_is_better else -delta
            gauge = forge.token(_Match("gauge", str(favour)))
            cells.append(f"{gauge} **{delta:+d}%**")
        out.append(f"| {icon} {name} | {'<br>'.join(resists) or '—'} | " + " | ".join(cells) + " |")
    return "\n".join(out)


class _Match:
    def __init__(self, kind, arg):
        self._g = (kind, arg)

    def group(self, i):
        return self._g[i - 1]


def _key(forge, name):
    return forge.token(_Match("key", name))


def settings_tiers(forge):
    _tiers()
    body = _config()
    keys = re.findall(r'= Bind\(section, "(\w+)"', body)
    if set(keys) != set(TIER_BLURBS):
        raise SystemExit(f"readme_gen: tier settings and TIER_BLURBS disagree: {sorted(set(keys) ^ set(TIER_BLURBS))}")
    out = ["| Setting | What it does |", "|---|---|"]
    out += [f"| {_key(forge, k)} | {TIER_BLURBS[k]} |" for k in keys]
    return "\n".join(out)


def _table(forge, synced):
    out = ["| Section | Setting | Default | What it does |", "|---|---|---|---|"]
    for section, key, default, is_synced in _settings():
        if is_synced == synced:
            out.append(f"| {section} | {_key(forge, key)} | {default} | {BLURBS[key]} |")
    return "\n".join(out)


def settings_synced(forge):
    return _table(forge, True)


def settings_local(forge):
    return _table(forge, False)
