import json, re, sys, collections
c = json.load(open(sys.argv[1]))
cats = [
 ("Rails", r"\b(rail|rails|handrail|hand rail|railing|guard ?rail|flat ?bar|grind)\b"),
 ("Boxes", r"\b(fun ?box|grind ?box|skate ?box|manual ?pad|box rail)\b"),
 ("Ledges", r"\b(ledge|ledges|curb|kerb|bench|benches|jersey|barrier|barricade|concrete block|planter|block)\b"),
 ("Tubes", r"\b(pipe|pipes|tube|culvert|drum|barrel|beam|girder|i-beam|log|logs)\b"),
 ("Skatepark", r"\b(skate ?park|skatepark|ramp|quarter ?pipe|kicker|spine|bowl|half ?pipe)\b"),
 ("Street", r"\b(bike rack|bollard|picnic|table|dumpster|container|stair|stairs|bus stop|hydrant|lamp|street ?light|sign|fence|pallet|tire|tyre|scaffold)\b"),
 ("Mountain", r"\b(snow ?cannon|snow ?gun|snowmobile|snowcat|chair ?lift|ski ?lift|gondola|ski|snow|stump|boulder|rock|fallen tree)\b"),
]
bad = r"\b(girl|boy|woman|man|character|anime|rig|rigged|car|truck|train|locomotive|wagon|gun|rifle|weapon|sword|helmet|shoe|shoes|glove|jewel|ring|necklace|chair|sofa|bed|toy|lego|minecraft|pokemon|game ?boy|guitar|bottle|cup|mug|phone|robot|ship|boat|plane|airplane|house|building|city|scene|room|interior|diorama|terrain|landscape|map|level|kit|pack|collection|set|bundle|assets)\b"
out = []
for m in c:
    n = m["name"].lower()
    if re.search(bad, n): continue
    for cat, rx in cats:
        if re.search(rx, n):
            m["cat"] = cat; out.append(m); break
out.sort(key=lambda m: ([x[0] for x in cats].index(m["cat"]), m["faces"]))
cnt = collections.Counter(m["cat"] for m in out)
print(len(out), dict(cnt))
json.dump(out, open(sys.argv[2], "w"), indent=0)
for cat in [x[0] for x in cats]:
    a = [m for m in out if m["cat"] == cat]
    print("\n==", cat, len(a)); print("; ".join(f'{m["name"][:30]} ({m["faces"]//1000}k)' for m in a[:40]))
