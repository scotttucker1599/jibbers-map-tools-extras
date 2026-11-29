# Jibbers Map Tools Extras

Community editor tools for making maps for **Jibbers**, built on top of the official
[Jibbers Map Tools](https://github.com/jibbers-ski/Map-Tools) package. Not made by or affiliated with the Jibbers developers.

## Install

1. Set up a map project with the official Jibbers Map Tools (the Jibbers map template).
2. In Unity: **Window → Package Manager → + → Add package from git URL…** and paste:
   ```
   https://github.com/scotttucker1599/jibbers-map-tools-extras.git
   ```
3. The tools appear under the **Tools → Jibbers** and **Tools → Shredsauce** menus.

Requires Unity 6 (made with 6000.3) and URP, like the Jibbers template.

## Tools

| Menu | What it does |
|---|---|
| **Tools → Shredsauce → Jump Placer** | Click to place jumps (kicker, deck, landing) carved into the terrain. Shapes come from 193 real park jumps measured from Shredsauce maps (Small / Medium / Large / XL presets), or set your own. **Kicker only** mode places just a kicker with adjustable length. Full undo. |
| **Tools → Jibbers → Object Placer** | Browse objects in a thumbnail grid (game placeholders, the generated rail library, your own models) and click to place them on the snow. Follows slope, auto-aims down the fall line, and **auto-builds snow lips** in front of rails and boxes. **Fence mode**: click points and it lays copies of any object end to end along the line. |
| **Tools → Jibbers → Object Inserter** | Turn any model into a Jibbers object: choose **Rail / Snow / Generic**, adds colliders the exporter accepts. Every model you import is set to **Read/Write** automatically. |
| **Tools → Jibbers → Terrain Importer** | Load a heightmap (PNG / JPG / EXR / 16-bit RAW) or an existing TerrainData and put it anywhere: as a **new terrain** set up for the Map Exporter, or **stamped into** your terrain (replace, raise, max or min), rotated and scaled. Full undo. |
| **Tools → Jibbers → Build Terrain Park / Build Untitled Map** | Example map builders (see below). |
| **Tools → Jibbers → Generate Rail Library** | Generates 1000+ rails, boxes, tubes and ledges (flat, down, kinked, rainbow, C, S, wave…) as ready-to-place prefabs for the Object Placer. |
| **Tools → Jibbers → Fix Colliders** | Replaces non-convex mesh colliders (which the exporter rejects) with fitted convex colliders, in open scenes and the rail library. |
| **Tools → Jibbers → Import Game Models** | Builds Object Placer prefabs from model data converted with `Tools~/python/glb2jib.py`. |

### Extra scripts

- `Editor/MapBuilders` – the scripts that built two example maps (a terrain park and a map from an FBX). They need their own data files, so treat them as examples of building a whole map from code.
- `Editor/ShredsaucePort` – scripts used to port Shredsauce map data and to measure its jumps (they produced `ShredsauceJumpLibrary.json`). They need that map data, which isn't included.
- `Tools~/python` – helper scripts (Unity doesn't import this folder): a binary FBX reader, glTF/GLB inspector and converter, jump measuring scripts, and a Blender batch script for downloading Sketchfab models with your own API key.

## Notes

- No game assets are included: no models, textures or data ripped from Jibbers or Shredsauce, and no Sketchfab downloads. Only code and measured jump shape numbers.
- If you download Sketchfab models, respect each model's license and credit the authors.

## License

MIT – see [LICENSE](LICENSE).
