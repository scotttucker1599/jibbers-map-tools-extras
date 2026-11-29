import json, urllib.request, urllib.parse, time, sys
qs = ["snowboard rail","ski rail","snow rail","grind rail","skate rail","skatepark rail","skate handrail","handrail","hand rail","stair rail","railing","guard rail","guardrail","metal railing","fence rail",
      "rainbow rail","kinked rail","funbox","fun box","grind box","skate box","ledge","skate ledge","concrete ledge","manual pad","grind ledge","jersey barrier","concrete barrier","traffic barrier",
      "picnic table","park bench","bench","bike rack","pipe","metal pipe","steel pipe","culvert","barrel","oil drum","tube","beam","i-beam","steel beam","girder","scaffolding","shipping container","dumpster",
      "skatepark","skate park","skate ramp","quarter pipe","kicker ramp","bmx ramp","flat bar","picnic bench","bollard","hydrant","bus stop","playground","street furniture","barricade","road barrier","rail road","railroad track",
      "planter","concrete block","cinder block","wall ride","pallet","tire","log","wooden log","fallen tree","stump","rock","boulder","snowmobile","snowcat","gondola","ski lift","chairlift","ski","snow cannon","snow gun","street sign","lamp post","street light"]
ok_lic = {"CC Attribution", "CC0 Public Domain", "CC Attribution-ShareAlike"}
found = {}
for q in qs:
    url = "https://api.sketchfab.com/v3/search?" + urllib.parse.urlencode(dict(type="models", downloadable="true", count=24, q=q, max_face_count=60000))
    pages = 0
    while url and pages < 3:
        try:
            d = json.load(urllib.request.urlopen(urllib.request.Request(url, headers={"User-Agent": "map-tools-script"}), timeout=30))
        except Exception as e:
            print("ERR", q, e); break
        for m in d.get("results", []):
            lic = (m.get("license") or {}).get("label", "?")
            fc = m.get("faceCount") or 0
            if lic not in ok_lic or fc > 60000 or fc == 0: continue
            if m["uid"] not in found:
                found[m["uid"]] = dict(uid=m["uid"], name=m["name"], faces=fc, license=lic, author=(m.get("user") or {}).get("username"),
                                      url=m.get("viewerUrl"), query=q)
        url = d.get("next"); pages += 1
        time.sleep(0.3)
    print(f"{q}: total {len(found)}", flush=True)
json.dump(list(found.values()), open(sys.argv[1], "w"), indent=0)
