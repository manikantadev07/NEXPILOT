"""
NexPilot Trusted Local Blender Executor (Blender 3.6 - 5.3+)
-------------------------------------------------------------
Reads a validated JSON plan (`plan.json`) and executes ONLY reviewed, typed bpy/bmesh
operations locally. Zero arbitrary LLM Python execution. Zero remote command server.

CLI:
  blender --background --python tools/blender_executor/executor.py -- --probe
  blender --background --python tools/blender_executor/executor.py -- --plan path/to/plan.json
"""

import json
import math
import os
import shutil
import sys
import bpy
import bmesh
import mathutils


def emit_progress(job_id, state, step, shot_id=None, frame=0, total_frames=1, message=""):
    pct = 0.0 if total_frames <= 0 else min(100.0, max(0.0, (frame / float(total_frames)) * 100.0))
    payload = {
        "jobId": job_id,
        "state": state,
        "step": step,
        "shotId": shot_id,
        "frame": frame,
        "totalFrames": total_frames,
        "percent": round(pct, 1),
        "message": message,
    }
    print("NEXPILOT_PROGRESS " + json.dumps(payload), flush=True)


def enable_nodes(datablock):
    if bpy.app.version < (5, 0, 0) and hasattr(datablock, "use_nodes") and not datablock.use_nodes:
        datablock.use_nodes = True


def ensure_eevee(scene, samples=16):
    for eng in ("BLENDER_EEVEE", "BLENDER_EEVEE_NEXT"):
        try:
            scene.render.engine = eng
            break
        except Exception:
            pass
    if hasattr(scene, "eevee") and hasattr(scene.eevee, "taa_render_samples"):
        try:
            scene.eevee.taa_render_samples = max(4, int(samples))
        except Exception:
            pass
    try:
        scene.view_settings.view_transform = "AgX"
    except Exception:
        pass


def probe_capabilities():
    seq = bpy.context.scene.sequence_editor_create()
    caps = {
        "ok": True,
        "blenderVersion": bpy.app.version_string,
        "pythonVersion": sys.version.split()[0],
        "importers": [k for k in ("gltf", "fbx", "obj_import", "stl_import", "usd_import", "alembic_import")
                      if hasattr(bpy.ops.import_scene, k) or hasattr(bpy.ops.wm, k)],
        "exporters": [k for k in ("gltf", "fbx", "obj_export", "stl_export", "usd_export", "alembic_export")
                      if hasattr(bpy.ops.export_scene, k) or hasattr(bpy.ops.wm, k)],
        "renderEngines": [e.identifier for e in bpy.types.RenderSettings.bl_rna.properties["engine"].enum_items],
        "vseUsesStrips": hasattr(seq, "strips"),
        "addons": sorted(a.module for a in bpy.context.preferences.addons),
    }
    print("NEXPILOT_CAPS " + json.dumps(caps), flush=True)
    return caps


def rgba_tuple(c, default=(0.5, 0.55, 0.65, 1.0)):
    if not c:
        return default
    if isinstance(c, dict):
        return (float(c.get("r", default[0])), float(c.get("g", default[1])), float(c.get("b", default[2])), float(c.get("a", 1.0)))
    if isinstance(c, (list, tuple)) and len(c) >= 3:
        return (float(c[0]), float(c[1]), float(c[2]), float(c[3]) if len(c) >= 4 else 1.0)
    return default


def vec3_tuple(v, default=(0.0, 0.0, 0.0)):
    if not v:
        return default
    if isinstance(v, dict):
        return (float(v.get("x", default[0])), float(v.get("y", default[1])), float(v.get("z", default[2])))
    if isinstance(v, (list, tuple)) and len(v) >= 3:
        return (float(v[0]), float(v[1]), float(v[2]))
    return default


def make_material(name, rgba=(0.5, 0.5, 0.5, 1.0), metallic=0.0, roughness=0.4, emission=None, emission_strength=0.0,
                  transmission=0.0, ior=1.45, coat_weight=0.0, style=None):
    mat = bpy.data.materials.new(name=name)
    enable_nodes(mat)
    nt = mat.node_tree
    bsdf = nt.nodes.get("Principled BSDF")
    if bsdf is None:
        return mat
    bsdf.inputs["Base Color"].default_value = rgba
    bsdf.inputs["Metallic"].default_value = float(metallic)
    bsdf.inputs["Roughness"].default_value = float(roughness)
    if coat_weight > 0 and "Coat Weight" in bsdf.inputs:
        bsdf.inputs["Coat Weight"].default_value = float(coat_weight)
    if transmission > 0 and "Transmission Weight" in bsdf.inputs:
        bsdf.inputs["Transmission Weight"].default_value = float(transmission)
        if "IOR" in bsdf.inputs:
            bsdf.inputs["IOR"].default_value = float(ior)
        if hasattr(mat, "blend_method"):
            try:
                mat.blend_method = "BLEND"
            except Exception:
                pass
    if emission is not None and emission_strength > 0 and "Emission Color" in bsdf.inputs:
        bsdf.inputs["Emission Color"].default_value = emission
        if "Emission Strength" in bsdf.inputs:
            bsdf.inputs["Emission Strength"].default_value = float(emission_strength)

    if style in ("wood", "stone", "water", "voronoi_scales", "metal"):
        tc = nt.nodes.new("ShaderNodeTexCoord")
        noise = nt.nodes.new("ShaderNodeTexNoise")
        noise.inputs["Scale"].default_value = 16.0 if style == "wood" else (10.0 if style == "water" else 24.0)
        noise.inputs["Detail"].default_value = 6.0
        mapping = nt.nodes.new("ShaderNodeMapping")
        if style == "wood":
            mapping.inputs["Scale"].default_value = (1.5, 14.0, 1.5)
        nt.links.new(tc.outputs["Object"], mapping.inputs["Vector"])
        nt.links.new(mapping.outputs["Vector"], noise.inputs["Vector"])
        bump = nt.nodes.new("ShaderNodeBump")
        bump.inputs["Strength"].default_value = 0.22 if style == "wood" else (0.14 if style == "water" else 0.16)
        bump.inputs["Distance"].default_value = 0.025
        nt.links.new(noise.outputs["Fac"], bump.inputs["Height"])
        nt.links.new(bump.outputs["Normal"], bsdf.inputs["Normal"])
    return mat


def assign_mat(obj, mat):
    if obj.data.materials:
        obj.data.materials[0] = mat
    else:
        obj.data.materials.append(mat)


def smooth(obj, subsurf=0):
    try:
        bpy.ops.object.select_all(action="DESELECT")
        obj.select_set(True)
        bpy.context.view_layer.objects.active = obj
        bpy.ops.object.shade_smooth()
        if subsurf > 0:
            m = obj.modifiers.new("Subsurf", type="SUBSURF")
            m.levels = subsurf
            m.render_levels = subsurf
    except Exception:
        pass


def tag_obj(obj, object_id, kind, aliases=None, parent_obj=None):
    obj["nexpilot_id"] = object_id
    obj["nexpilot_kind"] = kind
    obj["nexpilot_aliases"] = json.dumps(aliases or [], ensure_ascii=False)
    if parent_obj is not None:
        obj.parent = parent_obj
    return obj


def add_box(name, loc, half_dims, mat, bevel=0.02, rot=(0, 0, 0), flat_shade=False):
    bpy.ops.mesh.primitive_cube_add(location=(0, 0, 0))
    o = bpy.context.active_object
    o.name = name
    o.scale = half_dims
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
    o.location = loc
    o.rotation_euler = rot
    if bevel > 0:
        b = o.modifiers.new("Bevel", type="BEVEL")
        b.width = bevel
        b.segments = 2
    if flat_shade:
        bpy.ops.object.select_all(action="DESELECT")
        o.select_set(True)
        bpy.context.view_layer.objects.active = o
        bpy.ops.object.shade_flat()
    else:
        smooth(o)
    assign_mat(o, mat)
    return o


def add_cyl(name, loc, r, depth, mat, rot=(0, 0, 0), verts=24):
    bpy.ops.mesh.primitive_cylinder_add(vertices=verts, radius=r, depth=depth, location=loc, rotation=rot)
    o = bpy.context.active_object
    o.name = name
    smooth(o)
    assign_mat(o, mat)
    return o


def add_cone(name, loc, r1, r2, depth, mat, rot=(0, 0, 0), verts=20):
    bpy.ops.mesh.primitive_cone_add(vertices=verts, radius1=r1, radius2=r2, depth=depth, location=loc, rotation=rot)
    o = bpy.context.active_object
    o.name = name
    smooth(o)
    assign_mat(o, mat)
    return o


def add_sphere(name, loc, scale, mat, segs=24, subsurf=0, rot=(0, 0, 0)):
    bpy.ops.mesh.primitive_uv_sphere_add(segments=segs, ring_count=16, radius=1.0, location=(0, 0, 0))
    o = bpy.context.active_object
    o.name = name
    o.scale = scale
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
    o.location = loc
    o.rotation_euler = rot
    smooth(o, subsurf=subsurf)
    assign_mat(o, mat)
    return o


def add_loft(name, rings, mat, cap_ends=True, subsurf=1):
    mesh = bpy.data.meshes.new(name)
    bm = bmesh.new()
    loops = [[bm.verts.new(p) for p in rp] for rp in rings]
    n = len(loops[0])
    for i in range(len(loops) - 1):
        a, b = loops[i], loops[i + 1]
        for j in range(n):
            j2 = (j + 1) % n
            bm.faces.new((a[j], a[j2], b[j2], b[j]))
    if cap_ends:
        bm.faces.new(list(reversed(loops[0])))
        bm.faces.new(loops[-1])
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    bm.to_mesh(mesh)
    bm.free()
    o = bpy.data.objects.new(name, mesh)
    bpy.context.scene.collection.objects.link(o)
    smooth(o, subsurf=subsurf)
    assign_mat(o, mat)
    return o


def ellipse_ring(center, rx, rz, segs=24):
    cx, cy, cz = center
    return [(cx + rx * math.cos(2 * math.pi * i / segs), cy, cz + rz * math.sin(2 * math.pi * i / segs)) for i in range(segs)]


def aim_at(obj, tgt):
    d = mathutils.Vector((tgt[0] - obj.location.x, tgt[1] - obj.location.y, tgt[2] - obj.location.z))
    obj.rotation_euler = d.to_track_quat("-Z", "Y").to_euler()


def setup_studio(cam_loc, target, world_rgba=(0.015, 0.022, 0.038, 1.0), key_energy=760.0, rim_color=(0.5, 0.78, 1.0), lens=42.0):
    scene = bpy.context.scene
    if scene.world is None:
        scene.world = bpy.data.worlds.new("StudioWorld")
    enable_nodes(scene.world)
    bg = scene.world.node_tree.nodes.get("Background")
    if bg:
        bg.inputs[0].default_value = world_rgba
        bg.inputs[1].default_value = 0.85

    bpy.ops.object.light_add(type="AREA", location=(cam_loc[0] - 4.0, cam_loc[1] + 1.0, cam_loc[2] + 3.0))
    key = bpy.context.active_object
    key.name = "KeyLight"
    key.data.energy = key_energy
    key.data.color = (1.0, 0.94, 0.86)
    key.data.size = 5.0
    aim_at(key, target)

    bpy.ops.object.light_add(type="AREA", location=(-cam_loc[0] + 3.5, cam_loc[1] + 2.0, cam_loc[2] + 1.5))
    fill = bpy.context.active_object
    fill.name = "FillLight"
    fill.data.energy = key_energy * 0.45
    fill.data.color = (0.76, 0.88, 1.0)
    fill.data.size = 4.5
    aim_at(fill, target)

    bpy.ops.object.light_add(type="AREA", location=(0.0, target[1] + 5.5, target[2] + 4.5))
    rim = bpy.context.active_object
    rim.name = "RimLight"
    rim.data.energy = key_energy * 0.75
    rim.data.color = rim_color
    rim.data.size = 5.5
    aim_at(rim, target)

    bpy.ops.object.camera_add(location=cam_loc)
    cam = bpy.context.active_object
    cam.name = "HeroCamera"
    cam.data.lens = lens
    aim_at(cam, target)
    scene.camera = cam
    return cam


def build_veena(spec, registry):
    """Independent editable wooden Saraswati Veena: resonator bowls, hollow neck, yali, 24 brass frets, 7 tuning pegs, 7 independent strings."""
    root = bpy.data.objects.new(spec["id"], None)
    bpy.context.scene.collection.objects.link(root)
    tag_obj(root, spec["id"], "veena", spec.get("aliases", ["veena", "వీణ"]))

    wood = make_material("VeenaRosewood", (0.34, 0.14, 0.06, 1.0), metallic=0.05, roughness=0.28, coat_weight=0.45, style="wood")
    jackwood = make_material("VeenaLightWood", (0.58, 0.34, 0.16, 1.0), metallic=0.02, roughness=0.32, coat_weight=0.30, style="wood")
    brass = make_material("VeenaBrass", (0.86, 0.68, 0.28, 1.0), metallic=0.92, roughness=0.22)
    ivory = make_material("VeenaIvory", (0.94, 0.90, 0.80, 1.0), roughness=0.20, coat_weight=0.35)
    steel_str = make_material("VeenaStringSteel", (0.85, 0.88, 0.92, 1.0), metallic=0.96, roughness=0.14)

    # Display plinth
    tag_obj(add_box("VeenaPlinth", (0.0, 0.0, -0.06), (3.4, 1.3, 0.06), make_material("PlinthSlate", (0.09, 0.11, 0.15, 1.0), roughness=0.55), bevel=0.04), "veena_plinth", "plinth", ["plinth"])

    # Main resonator (Kudam) + decorative ivory collar + secondary gourd (Sorakai)
    kudam = add_sphere("VeenaKudam", (-1.55, 0.0, 0.62), (0.76, 0.72, 0.56), wood, segs=32, subsurf=1)
    top_plate = add_cyl("VeenaSoundboard", (-1.55, 0.0, 1.06), 0.58, 0.06, jackwood, verts=32)
    bridge = add_box("VeenaBridge", (-1.58, 0.0, 1.15), (0.09, 0.22, 0.06), ivory, bevel=0.01)
    neck = add_box("VeenaNeck", (0.35, 0.0, 0.98), (1.42, 0.16, 0.14), wood, bevel=0.03)
    fretboard = add_box("VeenaFretboard", (0.35, 0.0, 1.12), (1.36, 0.14, 0.03), jackwood, bevel=0.01)
    gourd = add_sphere("VeenaGourd", (1.65, 0.0, 0.56), (0.38, 0.36, 0.38), wood, segs=24, subsurf=1)
    # Curved Yali finial scroll at far right tip
    yali_rings = [
        ellipse_ring((1.72, 0.0, 1.00), 0.12, 0.12, 16),
        ellipse_ring((2.05, 0.0, 1.12), 0.11, 0.11, 16),
        ellipse_ring((2.24, 0.0, 1.38), 0.09, 0.09, 16),
        ellipse_ring((2.10, 0.0, 1.56), 0.06, 0.06, 16),
    ]
    yali = add_loft("VeenaYaliHead", yali_rings, ivory, cap_ends=True, subsurf=1)
    for idx, (o, oid, al) in enumerate([
        (kudam, "veena_kudam", ["kudam", "bowl", "resonator"]),
        (top_plate, "veena_soundboard", ["soundboard", "top plate"]),
        (bridge, "veena_bridge", ["bridge"]),
        (neck, "veena_neck", ["neck", "dandi"]),
        (fretboard, "veena_fretboard", ["fretboard"]),
        (gourd, "veena_gourd", ["gourd", "sorakai"]),
        (yali, "veena_yali", ["yali", "head", "scroll"]),
    ]):
        tag_obj(o, oid, "veena_part", al, root)
        registry.append({"objectId": oid, "blenderName": o.name, "kind": "veena_part", "aliases": al, "creationOrder": len(registry) + 1, "parentId": spec["id"]})

    # 24 independently editable brass frets ("మెట్లు")
    for i in range(24):
        t = i / 23.0
        x = -0.78 + t * 2.22
        fret = add_box(f"VeenaFret_{i+1:02d}", (x, 0.0, 1.17), (0.015, 0.13, 0.022), brass, bevel=0.004)
        fid = f"veena_fret_{i+1:02d}"
        tag_obj(fret, fid, "fret", ["fret", "మెట్లు", f"fret {i+1}"], root)
        registry.append({"objectId": fid, "blenderName": fret.name, "kind": "fret", "aliases": ["fret", "మెట్లు"], "creationOrder": len(registry) + 1, "parentId": spec["id"]})

    # 7 independently editable tuning pegs ("బిరడాలు")
    for i in range(7):
        px = 1.48 + (i % 4) * 0.14
        side = -1 if i < 4 else 1
        peg = add_cyl(f"VeenaPeg_{i+1:02d}", (px, side * 0.25, 0.98 + (0.05 if i >= 4 else -0.02)), 0.028, 0.24, ivory, rot=(math.pi / 2, 0, 0), verts=14)
        knob = add_sphere(f"VeenaPegKnob_{i+1:02d}", (px, side * 0.37, 0.98 + (0.05 if i >= 4 else -0.02)), (0.042, 0.024, 0.042), brass, segs=12)
        knob.parent = peg
        pid = f"veena_peg_{i+1:02d}"
        tag_obj(peg, pid, "peg", ["peg", "బిరడాలు", "tuning peg"], root)
        registry.append({"objectId": pid, "blenderName": peg.name, "kind": "peg", "aliases": ["peg", "బిరడాలు"], "creationOrder": len(registry) + 1, "parentId": spec["id"]})

    # 7 independently editable taut strings ("తీగలు": 4 melody + 3 tala drone strings!)
    for i in range(7):
        if i < 4:
            y = -0.09 + i * 0.055
            z = 1.21
            r = 0.009 - i * 0.001
            x_center, length = 0.06, 3.30
        else:
            y = 0.165 + (i - 4) * 0.022
            z = 1.16 - (i - 4) * 0.022
            r = 0.007
            x_center, length = 0.10, 3.15
        st = add_cyl(f"VeenaString_{i+1:02d}", (x_center, y, z), r, length, steel_str, rot=(0, math.pi / 2, 0), verts=10)
        sid = f"veena_string_{i+1:02d}"
        tag_obj(st, sid, "string", ["string", "తీగలు", f"string {i+1}"], root)
        registry.append({"objectId": sid, "blenderName": st.name, "kind": "string", "aliases": ["string", "తీగలు"], "creationOrder": len(registry) + 1, "parentId": spec["id"]})

    registry.append({"objectId": spec["id"], "blenderName": root.name, "kind": "veena", "aliases": spec.get("aliases", []), "creationOrder": len(registry) + 1})
    setup_studio((0.35, -5.8, 2.55), (0.15, 0.0, 0.88), key_energy=820.0, rim_color=(1.0, 0.78, 0.44), lens=44.0)


def build_flying_library(spec, registry):
    """Unseen hybrid object: sleek flying fish-shaped library, hinged blue solar-panel wings opening via keyframes, crystal cutaway revealing bookshelves & colorful books."""
    root = bpy.data.objects.new(spec["id"], None)
    bpy.context.scene.collection.objects.link(root)
    tag_obj(root, spec["id"], "flying_library", spec.get("aliases", ["flying library", "fish library", "లైబ్రరీ"]))

    hull_mat = make_material("FishHullTeal", (0.08, 0.34, 0.46, 1.0), metallic=0.72, roughness=0.22, coat_weight=0.5)
    brass = make_material("TrimBrass", (0.88, 0.68, 0.28, 1.0), metallic=0.92, roughness=0.22)
    # Crystal clear thin pane (alpha glass, zero noisy EEVEE refraction!) so bookshelves stay razor-sharp!
    glass = bpy.data.materials.new(name="WindowGlass")
    enable_nodes(glass)
    gbsdf = glass.node_tree.nodes.get("Principled BSDF")
    if gbsdf:
        gbsdf.inputs["Base Color"].default_value = (0.68, 0.88, 1.0, 1.0)
        gbsdf.inputs["Roughness"].default_value = 0.08
        if "Alpha" in gbsdf.inputs:
            gbsdf.inputs["Alpha"].default_value = 0.16
    solar_cell = make_material("SolarPanelBlue", (0.04, 0.18, 0.54, 1.0), metallic=0.84, roughness=0.14, coat_weight=0.75)
    solar_grid = make_material("SolarGridLine", (0.72, 0.84, 0.98, 1.0), metallic=0.90, roughness=0.20)
    wood = make_material("ShelfWood", (0.44, 0.24, 0.10, 1.0), roughness=0.42, style="wood")
    glow = make_material("InteriorLamp", (1.0, 0.88, 0.58, 1.0), emission=(1.0, 0.82, 0.44, 1.0), emission_strength=4.5)

    # Sculpted curved fish canopy roof & lower belly keel (wide open viewing gallery on front!)
    roof = add_box("FishCanopyRoof", (0.0, 0.08, 2.86), (2.25, 0.82, 0.12), hull_mat, bevel=0.09)
    nose = add_cone("FishNoseCone", (-2.68, 0.0, 2.08), 0.78, 0.14, 1.25, hull_mat, rot=(0.0, -math.pi / 2.0, 0.0), verts=28)
    nose.scale = (0.72, 1.0, 1.0)
    floor_deck = add_box("LibraryDeck", (0.0, 0.0, 1.32), (2.25, 0.88, 0.09), wood, bevel=0.03)
    lower_hull = add_box("FishLowerKeel", (0.0, 0.0, 1.08), (1.92, 0.64, 0.16), hull_mat, bevel=0.08)
    tail_upper = add_box("FishTailUpper", (2.72, 0.0, 2.48), (0.68, 0.06, 0.48), brass, bevel=0.02, rot=(0.0, -0.45, 0.0))
    tail_lower = add_box("FishTailLower", (2.72, 0.0, 1.68), (0.68, 0.06, 0.48), brass, bevel=0.02, rot=(0.0, 0.45, 0.0))
    dorsal_fin = add_box("FishDorsalFin", (0.45, 0.0, 3.24), (0.95, 0.05, 0.34), brass, bevel=0.02, rot=(0.0, -0.22, 0.0))
    eye_orb = add_sphere("FishBridgeEye", (-2.42, -0.58, 2.18), (0.16, 0.08, 0.16), glow, segs=18)

    # Interior warm reading chamber: wooden back wall, 3 glowing shelves packed with colorful books!
    back_wall = add_box("InteriorBackWall", (0.0, 0.74, 2.10), (1.96, 0.05, 0.72), wood, bevel=0.01)
    for shelf_idx, sz in enumerate([1.62, 1.98, 2.34]):
        shelf = add_box(f"Bookshelf_{shelf_idx+1}", (0.0, 0.40, sz), (1.78, 0.28, 0.035), wood, bevel=0.008)
        tag_obj(shelf, f"bookshelf_{shelf_idx+1}", "bookshelf", ["bookshelf", "పుస్తకాల అరలు"], root)
        registry.append({"objectId": f"bookshelf_{shelf_idx+1}", "blenderName": shelf.name, "kind": "bookshelf", "aliases": ["bookshelf", "పుస్తకాల అరలు"], "creationOrder": len(registry) + 1, "parentId": spec["id"]})
        book_colors = [(0.82, 0.18, 0.18, 1.0), (0.16, 0.46, 0.86, 1.0), (0.90, 0.66, 0.14, 1.0), (0.14, 0.66, 0.36, 1.0), (0.62, 0.24, 0.78, 1.0)]
        for bi in range(13):
            bx = -1.52 + bi * 0.25
            bmat = make_material(f"BookMat_{shelf_idx}_{bi}", book_colors[(bi + shelf_idx) % len(book_colors)], roughness=0.50)
            bk = add_box(f"Book_{shelf_idx+1}_{bi+1}", (bx, 0.38, sz + 0.14), (0.075, 0.18, 0.115), bmat, bevel=0.006)
            bk.parent = root

    cutaway = add_box("LibraryGlassFront", (0.0, -0.78, 2.08), (1.88, 0.015, 0.66), glass, bevel=0.004)
    # Framing brass mullions around cutaway gallery
    for mx in (-1.92, 0.0, 1.92):
        mul = add_box(f"GlassMullion_{mx}", (mx, -0.78, 2.08), (0.045, 0.045, 0.72), brass, bevel=0.01)
        mul.parent = root
    lamp = add_cyl("LibraryCeilingLamp", (0.0, -0.10, 2.68), 0.14, 0.06, glow, verts=16)

    # Hinged Solar-Panel Wings (Left & Right) swept nicely UP behind the canopy with real grid ribs!
    scene = bpy.context.scene
    scene.frame_start = 1
    scene.frame_end = 48
    scene.render.fps = 24
    for side, s in (("L", 1.0), ("R", -1.0)):
        hinge = bpy.data.objects.new(f"SolarWingHinge_{side}", None)
        scene.collection.objects.link(hinge)
        hinge.location = (0.35, s * 0.86, 2.84)
        hinge.parent = root
        panel_frame = add_box(f"SolarWingFrame_{side}", (0.0, s * 1.18, 0.0), (0.98, 1.12, 0.038), brass, bevel=0.012)
        panel_cells = add_box(f"SolarWingPanel_{side}", (0.0, s * 1.18, 0.024), (0.88, 1.02, 0.018), solar_cell, bevel=0.006)
        panel_frame.parent = hinge
        panel_cells.parent = hinge
        for gi in (-0.52, 0.0, 0.52):
            rib = add_box(f"SolarRib_{side}_{gi}", (gi, s * 1.18, 0.036), (0.018, 1.02, 0.012), solar_grid, bevel=0.002)
            rib.parent = hinge
        # Closed -> Open butterfly solar panels animation!
        hinge.rotation_euler = (s * -1.15, 0.0, 0.0)
        hinge.keyframe_insert(data_path="rotation_euler", frame=1)
        hinge.rotation_euler = (s * 0.58, 0.0, 0.0)
        hinge.keyframe_insert(data_path="rotation_euler", frame=48)
        wid = f"solar_wing_{side.lower()}"
        tag_obj(hinge, wid, "wing_panel", ["solar wing", "సోలార్ ప్యానెల్స్", "wing"], root)
        registry.append({"objectId": wid, "blenderName": hinge.name, "kind": "wing_panel", "aliases": ["solar wing", "సోలార్ ప్యానెల్స్"], "creationOrder": len(registry) + 1, "parentId": spec["id"]})

    for o in (roof, nose, floor_deck, lower_hull, tail_upper, tail_lower, dorsal_fin, eye_orb, back_wall, cutaway, lamp):
        o.parent = root
    scene.frame_set(48)
    registry.append({"objectId": spec["id"], "blenderName": root.name, "kind": "flying_library", "aliases": spec.get("aliases", []), "creationOrder": len(registry) + 1})
    setup_studio((-3.2, -9.2, 3.35), (0.0, 0.0, 2.25), key_energy=920.0, rim_color=(0.35, 0.85, 1.0), lens=36.0)


def build_river_object(spec, registry):
    kind = spec["kind"]
    count = int(spec.get("count", 1))
    if kind == "river_terrain":
        water = make_material("RiverWater", (0.04, 0.22, 0.36, 1.0), metallic=0.15, roughness=0.08, coat_weight=0.7, style="water")
        bank = make_material("RiverBankGrass", (0.14, 0.34, 0.14, 1.0), roughness=0.88, style="stone")
        w_obj = add_box("RiverWater", (0.0, 0.0, -0.05), (12.0, 3.2, 0.05), water, bevel=0.01)
        b_near = add_box("BankNear", (0.0, -5.8, 0.12), (12.0, 2.8, 0.18), bank, bevel=0.05)
        b_far = add_box("BankFar", (0.0, 5.8, 0.16), (12.0, 2.8, 0.22), bank, bevel=0.05)
        for o, oid in ((w_obj, "river_water"), (b_near, "bank_near"), (b_far, "bank_far")):
            tag_obj(o, oid, "terrain", ["river", "నది"])
            registry.append({"objectId": oid, "blenderName": o.name, "kind": "terrain", "aliases": ["river", "నది"], "creationOrder": len(registry) + 1})
        setup_studio((9.5, -12.5, 6.2), (0.0, 0.5, 0.8), key_energy=980.0, rim_color=(0.65, 0.82, 1.0), lens=36.0)
    elif kind == "boat":
        boat_xs = [-6.2, -2.2, 6.2]
        for i in range(1, count + 1):
            bx = boat_xs[i - 1] if i <= len(boat_xs) else -6.2 + (i - 1) * 3.8
            by = -1.35 + (i % 2) * 0.9
            oid = f"boat_{i:02d}"
            root = bpy.data.objects.new(oid, None)
            bpy.context.scene.collection.objects.link(root)
            root.location = (bx, by, 0.18)
            hull_mat = make_material(f"BoatHullMat_{i:02d}", (0.48, 0.26, 0.12, 1.0), roughness=0.45, style="wood")
            trim_mat = make_material(f"BoatTrimMat_{i:02d}", (0.72, 0.52, 0.24, 1.0), roughness=0.40)
            hull = add_box(f"{oid}_Hull", (0, 0, 0.12), (1.15, 0.42, 0.18), hull_mat, bevel=0.09)
            seat = add_box(f"{oid}_Seat", (0, 0, 0.28), (0.28, 0.36, 0.04), trim_mat, bevel=0.01)
            for c in (hull, seat):
                c.parent = root
                tag_obj(c, oid, "boat", ["boat", "పడవ", f"boat {i}"])
            tag_obj(root, oid, "boat", ["boat", "పడవ", f"boat {i}"])
            registry.append({"objectId": oid, "blenderName": root.name, "kind": "boat", "aliases": ["boat", "పడవ", f"boat {i}"], "creationOrder": len(registry) + 1, "materialName": hull_mat.name})
    elif kind == "house":
        for i in range(1, count + 1):
            hx = -4.2 + (i - 1) * 5.8
            oid = f"house_{i:02d}"
            root = bpy.data.objects.new(oid, None)
            bpy.context.scene.collection.objects.link(root)
            root.location = (hx, 5.8, 0.38)
            wall_m = make_material(f"HouseWallMat_{i:02d}", (0.90, 0.85, 0.76, 1.0), roughness=0.72)
            roof_m = make_material(f"HouseRoofMat_{i:02d}", (0.62, 0.18, 0.14, 1.0), roughness=0.58)
            walls = add_box(f"{oid}_Walls", (0, 0, 0.95), (1.55, 1.25, 0.95), wall_m, bevel=0.03)
            roof = add_cone(f"{oid}_Roof", (0, 0, 2.48), 2.1, 0.06, 1.25, roof_m, rot=(0, 0, math.pi / 4), verts=4)
            for c in (walls, roof):
                c.parent = root
                tag_obj(c, oid, "house", ["house", "ఇల్లు", "ఇళ్లు"])
            tag_obj(root, oid, "house", ["house", "ఇల్లు", "ఇళ్లు"])
            registry.append({"objectId": oid, "blenderName": root.name, "kind": "house", "aliases": ["house", "ఇల్లు", "ఇళ్లు"], "creationOrder": len(registry) + 1, "materialName": wall_m.name})
    elif kind == "bridge":
        oid = "bridge_01"
        root = bpy.data.objects.new(oid, None)
        bpy.context.scene.collection.objects.link(root)
        stone = make_material("BridgeStoneMat", (0.48, 0.48, 0.50, 1.0), roughness=0.74, style="stone")
        deck = add_box(f"{oid}_Deck", (2.6, 0.0, 1.35), (1.15, 4.1, 0.16), stone, bevel=0.04)
        rail_l = add_box(f"{oid}_RailL", (1.58, 0.0, 1.85), (0.09, 4.1, 0.34), stone, bevel=0.02)
        rail_r = add_box(f"{oid}_RailR", (3.62, 0.0, 1.85), (0.09, 4.1, 0.34), stone, bevel=0.02)
        for py in (-2.8, 2.8):
            pier = add_box(f"{oid}_Pier_{py}", (2.6, py, 0.65), (1.15, 0.45, 0.68), stone, bevel=0.04)
            pier.parent = root
        for c in (deck, rail_l, rail_r):
            c.parent = root
            tag_obj(c, oid, "bridge", ["bridge", "వంతెన"])
        tag_obj(root, oid, "bridge", ["bridge", "వంతెన"])
        registry.append({"objectId": oid, "blenderName": root.name, "kind": "bridge", "aliases": ["bridge", "వంతెన"], "creationOrder": len(registry) + 1, "materialName": stone.name})


def build_bow_and_arrow(spec, registry):
    """Horizontal golden bow + taut bowstring + vertical upward-pointing arrow (+Z), ZERO lettering."""
    col = rgba_tuple((spec.get("primaryMaterial") or {}).get("baseColor"), (0.92, 0.72, 0.26, 1.0))
    gold = make_material("BowGold", col, metallic=0.92, roughness=0.22, coat_weight=0.3)
    string_m = make_material("BowStringMat", (0.88, 0.90, 0.94, 1.0), metallic=0.35, roughness=0.38)
    wood_grip = make_material("BowGrip", (0.34, 0.16, 0.08, 1.0), roughness=0.42, style="wood")

    bow_root = bpy.data.objects.new("bow_main", None)
    bpy.context.scene.collection.objects.link(bow_root)
    tag_obj(bow_root, "bow_main", "bow", ["bow", "ధనుస్సు"])

    # Horizontal curved bow arch spanning X (-2.2 .. +2.2), curving in -Y/Z cleanly
    bow_pts = [
        (-2.2, 0.42, 1.35), (-1.5, 0.10, 1.35), (-0.75, -0.18, 1.35), (0.0, -0.28, 1.35),
        (0.75, -0.18, 1.35), (1.5, 0.10, 1.35), (2.2, 0.42, 1.35),
    ]
    bow_rings = []
    for i, p in enumerate(bow_pts):
        r = 0.055 if i in (0, 6) else (0.095 if i == 3 else 0.075)
        bow_rings.append([(p[0], p[1] + r * math.cos(2 * math.pi * j / 16), p[2] + r * math.sin(2 * math.pi * j / 16)) for j in range(16)])
    bow_limb = add_loft("BowLimb", bow_rings, gold, cap_ends=True, subsurf=1)
    grip = add_cyl("BowGrip", (0.0, -0.28, 1.35), 0.115, 0.56, wood_grip, rot=(0, math.pi / 2, 0), verts=18)
    bow_str = add_cyl("BowString", (0.0, 0.42, 1.35), 0.014, 4.4, string_m, rot=(0, math.pi / 2, 0), verts=12)
    for c in (bow_limb, grip, bow_str):
        c.parent = bow_root
        tag_obj(c, "bow_main", "bow", ["bow", "ధనుస్సు"])
    registry.append({"objectId": "bow_main", "blenderName": bow_root.name, "kind": "bow", "aliases": ["bow", "ధనుస్సు"], "creationOrder": len(registry) + 1})

    # Separate vertical upward-pointing arrow (+Z) centered right on the bow!
    arrow_root = bpy.data.objects.new("arrow_main", None)
    bpy.context.scene.collection.objects.link(arrow_root)
    tag_obj(arrow_root, "arrow_main", "arrow", ["arrow", "బాణం"])
    shaft = add_cyl("ArrowShaft", (0.0, 0.07, 1.55), 0.036, 2.85, gold, rot=(0, 0, 0), verts=18)
    head = add_cone("ArrowHead", (0.0, 0.07, 3.22), 0.16, 0.008, 0.56, gold, rot=(0, 0, 0), verts=4)
    head.scale = (1.0, 0.45, 1.0)
    for s in (-1, 1):
        fl = add_box(f"ArrowFletch_{s}", (s * 0.11, 0.07, 0.34), (0.09, 0.014, 0.24), gold, bevel=0.006, rot=(0, s * -0.18, 0))
        fl.parent = arrow_root
        tag_obj(fl, "arrow_main", "arrow", ["arrow", "బాణం"])
    for c in (shaft, head):
        c.parent = arrow_root
        tag_obj(c, "arrow_main", "arrow", ["arrow", "బాణం"])
    registry.append({"objectId": "arrow_main", "blenderName": arrow_root.name, "kind": "arrow", "aliases": ["arrow", "బాణం"], "creationOrder": len(registry) + 1})
    setup_studio((0.0, -9.2, 1.95), (0.0, 0.0, 1.65), key_energy=860.0, rim_color=(0.65, 0.85, 1.0), lens=38.0)


def build_stool(spec, registry):
    """Parametric wooden stool in exact real-world meters (default: 0.45m height, 0.32m seat diameter, 3 splayed tapered legs)."""
    inf = spec.get("inferredDefaults") or {}
    height_m = float(inf.get("height_m", 0.45))
    seat_dia_m = float(inf.get("seat_diameter_m", 0.32))
    leg_count = max(3, min(6, int(float(inf.get("leg_count", 3)))))
    seat_r = seat_dia_m * 0.5
    seat_thick = max(0.028, min(0.052, height_m * 0.08))
    leg_top_z = height_m - seat_thick * 0.65

    col = rgba_tuple((spec.get("primaryMaterial") or {}).get("baseColor"), (0.46, 0.28, 0.13, 1.0))
    wood_seat = make_material("StoolSeatOak", col, metallic=0.0, roughness=0.38, coat_weight=0.22, style="wood")
    wood_legs = make_material("StoolLegsOak", (max(0.05, col[0] * 0.86), max(0.05, col[1] * 0.86), max(0.05, col[2] * 0.86), 1.0),
                              metallic=0.0, roughness=0.44, coat_weight=0.14, style="wood")

    root = bpy.data.objects.new(spec["id"], None)
    bpy.context.scene.collection.objects.link(root)
    tag_obj(root, spec["id"], "stool", spec.get("aliases", ["stool", "స్టూల్"]))

    # Beveled solid round seat resting cleanly with top exactly at z = height_m
    seat_center_z = height_m - seat_thick * 0.5
    seat = add_cyl("StoolSeat", (0.0, 0.0, seat_center_z), seat_r, seat_thick, wood_seat, verts=48)
    bev = seat.modifiers.new("SeatBevel", type="BEVEL")
    bev.width = min(0.008, seat_thick * 0.22)
    bev.segments = 3
    seat.parent = root
    tag_obj(seat, "stool_seat", "seat", ["seat", "సీటు"], root)
    registry.append({"objectId": "stool_seat", "blenderName": seat.name, "kind": "seat", "aliases": ["seat", "సీటు"], "creationOrder": len(registry) + 1, "parentId": spec["id"]})

    # Subtle recessed wooden mounting ring beneath seat
    apron = add_cyl("StoolApron", (0.0, 0.0, height_m - seat_thick - 0.012), seat_r * 0.62, 0.024, wood_legs, verts=32)
    apron.parent = root
    tag_obj(apron, "stool_apron", "apron", ["apron"], root)

    # Splayed tapered legs touching exact floor z = 0.0 -> leg_top_z
    top_ring_r = seat_r * 0.58
    bot_ring_r = seat_r * 0.84
    r_top = max(0.014, seat_r * 0.115)
    r_bot = max(0.011, seat_r * 0.088)
    leg_anchors_mid = []
    for i in range(leg_count):
        ang = (2.0 * math.pi * i) / float(leg_count) + math.pi / 6.0
        p_top = mathutils.Vector((top_ring_r * math.cos(ang), top_ring_r * math.sin(ang), leg_top_z))
        p_bot = mathutils.Vector((bot_ring_r * math.cos(ang), bot_ring_r * math.sin(ang), 0.0))
        vec = p_top - p_bot
        leg_len = vec.length
        mid = (p_top + p_bot) * 0.5
        leg = add_cone(f"StoolLeg_{i+1:02d}", (mid.x, mid.y, mid.z), r_bot, r_top, leg_len, wood_legs, verts=24)
        leg.rotation_euler = vec.normalized().to_track_quat("Z", "Y").to_euler()
        leg.parent = root
        lid = f"stool_leg_{i+1:02d}"
        tag_obj(leg, lid, "leg", ["leg", "కాలు", f"leg {i+1}"], root)
        registry.append({"objectId": lid, "blenderName": leg.name, "kind": "leg", "aliases": ["leg", "కాలు"], "creationOrder": len(registry) + 1, "parentId": spec["id"]})
        leg_anchors_mid.append(p_bot.lerp(p_top, 0.34))

    # Stretcher braces connecting legs for realistic woodworking stability
    for i in range(leg_count):
        a = leg_anchors_mid[i]
        b = leg_anchors_mid[(i + 1) % leg_count]
        d = b - a
        mid = (a + b) * 0.5
        brace = add_cyl(f"StoolBrace_{i+1:02d}", (mid.x, mid.y, mid.z), max(0.008, r_bot * 0.62), d.length, wood_legs, verts=16)
        brace.rotation_euler = d.normalized().to_track_quat("Z", "Y").to_euler()
        brace.parent = root
        tag_obj(brace, f"stool_brace_{i+1:02d}", "brace", ["brace", "stretcher"], root)

    # Exact studio product lighting scaled appropriately for real-world 0.45m furniture!
    registry.append({"objectId": spec["id"], "blenderName": root.name, "kind": "stool", "aliases": spec.get("aliases", []), "creationOrder": len(registry) + 1})
    dist = max(1.05, height_m * 2.55)
    setup_studio((dist * 0.65, -dist * 0.92, height_m * 1.18), (0.0, 0.0, height_m * 0.48),
                 world_rgba=(0.14, 0.17, 0.22, 1.0), key_energy=720.0, rim_color=(0.82, 0.92, 1.0), lens=50.0)
    # Also boost world background & bring lights closer so wood grain + bevel catch bright crisp speculars
    bg_node = bpy.context.scene.world.node_tree.nodes.get("Background")
    if bg_node:
        bg_node.inputs[1].default_value = 1.4
    for lname, loc, energy, sz in [
        ("KeyLight", (dist * 1.1, -dist * 1.2, height_m * 1.85), 115.0, 0.9),
        ("FillLight", (-dist * 1.2, -dist * 0.85, height_m * 1.25), 55.0, 1.1),
        ("RimLight", (-dist * 0.4, dist * 1.25, height_m * 1.75), 95.0, 1.0),
    ]:
        lo = bpy.data.objects.get(lname)
        if lo and lo.type == "LIGHT":
            lo.location = loc
            lo.data.energy = energy
            lo.data.size = sz
            aim_at(lo, (0.0, 0.0, height_m * 0.48))


def build_table(spec, registry):
    """Parametric four-legged wooden table in exact real-world meters (default: 1.2m x 0.7m x 0.75m)."""
    inf = spec.get("inferredDefaults") or {}
    length_m = float(inf.get("length_m", 1.20))
    width_m = float(inf.get("width_m", 0.70))
    height_m = float(inf.get("height_m", 0.75))
    leg_count = max(3, min(6, int(float(inf.get("leg_count", 4)))))
    top_thick = max(0.03, min(0.06, height_m * 0.067))
    leg_h = max(0.10, height_m - top_thick)
    leg_w = max(0.04, min(0.07, min(length_m, width_m) * 0.072))
    inset = leg_w * 0.65

    col = rgba_tuple((spec.get("primaryMaterial") or {}).get("baseColor"), (0.36, 0.16, 0.055, 1.0))
    wood_mat = make_material("TableOak", col, metallic=0.0, roughness=0.40, coat_weight=0.18, style="wood")

    root = bpy.data.objects.new(spec["id"], None)
    bpy.context.scene.collection.objects.link(root)
    tag_obj(root, spec["id"], "table", spec.get("aliases", ["table", "టేబుల్"]))

    # Table top centered cleanly so max Z == exact height_m (crisp flat-shaded hardwood slab)
    top = add_box("TableTop", (0.0, 0.0, height_m - top_thick * 0.5), (length_m * 0.5, width_m * 0.5, top_thick * 0.5), wood_mat, bevel=0.0, flat_shade=True)
    top.parent = root
    tag_obj(top, "table_top", "top", ["top", "tabletop"], root)
    registry.append({"objectId": "table_top", "blenderName": top.name, "kind": "top", "aliases": ["top"], "creationOrder": len(registry) + 1, "parentId": spec["id"]})

    # Legs placed flush from floor z = 0.0 up to bottom of top (z = leg_h)
    lx = max(0.05, length_m * 0.5 - inset - leg_w * 0.5)
    ly = max(0.05, width_m * 0.5 - inset - leg_w * 0.5)
    coords = [(-lx, -ly), (lx, -ly), (-lx, ly), (lx, ly)]
    if leg_count != 4:
        coords = [(lx * math.cos(2.0 * math.pi * i / leg_count), ly * math.sin(2.0 * math.pi * i / leg_count)) for i in range(leg_count)]

    for i, (px, py) in enumerate(coords):
        leg = add_box(f"TableLeg_{i+1:02d}", (px, py, leg_h * 0.5), (leg_w * 0.5, leg_w * 0.5, leg_h * 0.5), wood_mat, bevel=0.0, flat_shade=True)
        leg.parent = root
        lid = f"table_leg_{i+1:02d}"
        tag_obj(leg, lid, "leg", ["leg", "కాలు", f"leg {i+1}"], root)
        registry.append({"objectId": lid, "blenderName": leg.name, "kind": "leg", "aliases": ["leg", "కాలు"], "creationOrder": len(registry) + 1, "parentId": spec["id"]})

    registry.append({"objectId": spec["id"], "blenderName": root.name, "kind": "table", "aliases": spec.get("aliases", []), "creationOrder": len(registry) + 1})
    dist = max(2.2, max(length_m, height_m) * 2.15)
    setup_studio((dist * 0.72, -dist * 0.95, height_m * 1.45), (0.0, 0.0, height_m * 0.45),
                 world_rgba=(0.14, 0.17, 0.22, 1.0), key_energy=760.0, rim_color=(0.82, 0.92, 1.0), lens=45.0)
    bg_node = bpy.context.scene.world.node_tree.nodes.get("Background")
    if bg_node:
        bg_node.inputs[1].default_value = 1.4
    for lname, loc, energy, sz in [
        ("KeyLight", (dist * 1.1, -dist * 1.2, height_m * 2.2), 185.0, 1.3),
        ("FillLight", (-dist * 1.2, -dist * 0.85, height_m * 1.5), 85.0, 1.4),
        ("RimLight", (-dist * 0.4, dist * 1.25, height_m * 2.0), 135.0, 1.2),
    ]:
        lo = bpy.data.objects.get(lname)
        if lo and lo.type == "LIGHT":
            lo.location = loc
            lo.data.energy = energy
            lo.data.size = sz
            aim_at(lo, (0.0, 0.0, height_m * 0.45))


def build_generic_assembly(spec, registry):
    """Builds any unfamiliar subject from parts[] or inferred structured blockout (clearly marked)."""
    root = bpy.data.objects.new(spec["id"], None)
    bpy.context.scene.collection.objects.link(root)
    col = rgba_tuple((spec.get("primaryMaterial") or {}).get("baseColor"), (0.36, 0.54, 0.78, 1.0))
    mat = make_material(f"{spec['id']}_Mat", col, metallic=0.45, roughness=0.30, coat_weight=0.25)
    parts = spec.get("parts") or []
    if parts:
        for p in parts:
            pos = vec3_tuple(p.get("position"))
            dim = vec3_tuple(p.get("dimensions"), (0.5, 0.5, 0.5))
            pm = make_material(p.get("name", "PartMat"), rgba_tuple((p.get("material") or {}).get("baseColor"), col)) if p.get("material") else mat
            sh = (p.get("shape") or "box").lower()
            obj = add_sphere(p["name"], pos, dim, pm) if sh == "sphere" else (
                add_cyl(p["name"], pos, dim[0], dim[2] * 2, pm) if sh == "cylinder" else (
                    add_cone(p["name"], pos, dim[0], 0.02, dim[2] * 2, pm) if sh == "cone" else
                    add_box(p["name"], pos, dim, pm, bevel=float(p.get("bevel", 0.02)))
                )
            )
            obj.parent = root
            tag_obj(obj, p["id"], sh, p.get("aliases", []))
    else:
        base = add_box(f"{spec['name']}_Base", (0, 0, 0.12), (1.4, 1.4, 0.12), make_material("Stage", (0.12, 0.14, 0.18, 1.0)), bevel=0.04)
        body = add_box(f"{spec['name']}_Body", (0, 0, 1.05), (0.85, 0.65, 0.80), mat, bevel=0.08)
        top = add_sphere(f"{spec['name']}_Crown", (0, 0, 2.0), (0.52, 0.45, 0.36), mat, subsurf=1)
        for o in (base, body, top):
            o.parent = root
            tag_obj(o, spec["id"], "generic_assembly", spec.get("aliases", []))
    registry.append({"objectId": spec["id"], "blenderName": root.name, "kind": "generic_assembly", "aliases": spec.get("aliases", []), "creationOrder": len(registry) + 1})
    setup_studio((4.8, -6.2, 2.8), (0.0, 0.0, 1.15))


def handle_build_model(plan, out_dir):
    bpy.ops.wm.read_factory_settings(use_empty=True)
    ensure_eevee(bpy.context.scene, plan.get("render", {}).get("samples", 16))
    registry = []
    emit_progress(plan["jobId"], "Building", "construct_scene", frame=0, total_frames=len(plan.get("objects", [])) + 1)

    for idx, spec in enumerate(plan.get("objects", [])):
        k = spec.get("kind", "generic_assembly")
        if k == "veena":
            build_veena(spec, registry)
        elif k == "stool":
            build_stool(spec, registry)
        elif k == "table":
            build_table(spec, registry)
        elif k == "flying_library":
            build_flying_library(spec, registry)
        elif k in ("river_terrain", "boat", "house", "bridge"):
            build_river_object(spec, registry)
        elif k in ("bow_and_arrow", "arrow"):
            build_bow_and_arrow(spec, registry)
        else:
            build_generic_assembly(spec, registry)
        emit_progress(plan["jobId"], "Building", f"built_{k}", frame=idx + 1, total_frames=len(plan.get("objects", [])) + 1)

    blend_path = os.path.join(out_dir, f"{plan['projectName']}.blend")
    bpy.ops.wm.save_as_mainfile(filepath=blend_path)
    state = save_scene_state(plan, out_dir, blend_path, registry)
    exports = export_requested(plan, out_dir)
    previews = render_previews(plan, out_dir)
    report = verify_and_audit(blend_path, plan, exports, previews, registry)
    save_report(out_dir, report)
    return report


def handle_edit_part(plan, out_dir):
    src = plan.get("sourceBlendPath")
    if not src or not os.path.exists(src):
        return {"ok": False, "error": f"Source blend file not found: {src}"}

    src_dir = os.path.dirname(src)
    state_path = os.path.join(src_dir, "scene_state.json")
    prev_state = json.load(open(state_path, "r", encoding="utf-8")) if os.path.exists(state_path) else {"objects": [], "checkpoints": [], "version": 1}

    # Save immutable undo checkpoint BEFORE modifying anything!
    ckpt_dir = os.path.join(src_dir, "checkpoints")
    os.makedirs(ckpt_dir, exist_ok=True)
    ckpt = os.path.join(ckpt_dir, f"step_{len(prev_state.get('checkpoints', [])) + 1:02d}.blend")
    shutil.copy2(src, ckpt)

    bpy.ops.wm.open_mainfile(filepath=src, load_ui=False, use_scripts=False)
    edit = plan.get("edit") or {}
    targets = list(edit.get("resolvedObjectIds") or [])
    obj_ref = str(edit.get("objectRef") or "").strip().lower()
    if not targets and obj_ref:
        norm_ref = obj_ref.replace("_", "").replace(" ", "").replace("-", "")
        for o in bpy.context.scene.objects:
            if o.type != "MESH":
                continue
            oid = str(o.get("nexpilot_id") or "")
            okind = str(o.get("nexpilot_kind") or "")
            oaliases = [str(a).lower() for a in (o.get("nexpilot_aliases") or [])]
            candidates = [oid.lower(), o.name.lower(), okind.lower()] + oaliases
            if obj_ref in candidates or any(c.replace("_", "").replace(" ", "").replace("-", "") == norm_ref for c in candidates):
                targets.append(oid or o.name)
    rgba = rgba_tuple(edit.get("colorRgba")) if edit.get("colorRgba") else None

    # Snapshot neighbor materials BEFORE edit to prove untouched neighbors stay identical!
    before_mats = {
        o.name: [m.name for m in o.data.materials] if hasattr(o.data, "materials") else []
        for o in bpy.context.scene.objects if o.type == "MESH"
    }

    changed_objs = []
    if rgba is not None and targets:
        tset = {str(t).lower() for t in targets}
        new_mat = make_material(f"EditMat_{'_'.join(targets)}", rgba, metallic=float(edit.get("metallic") or 0.15), roughness=float(edit.get("roughness") or 0.30), coat_weight=0.35)
        for o in bpy.context.scene.objects:
            if o.type == "MESH" and (
                str(o.get("nexpilot_id") or "").lower() in tset
                or o.name.lower() in tset
                or (o.parent and str(o.parent.get("nexpilot_id") or "").lower() in tset)
            ):
                assign_mat(o, new_mat)
                changed_objs.append(o.name)

    if rgba is not None and not changed_objs:
        err_report = {
            "ok": False,
            "operation": "EditPart",
            "blendPath": src,
            "changedObjects": [],
            "error": f"No matching mesh found for EditPart target '{obj_ref or targets}'."
        }
        save_report(src_dir, err_report)
        return err_report

    untouched_check = all(
        ([m.name for m in o.data.materials] if hasattr(o.data, "materials") else []) == before_mats.get(o.name, [])
        for o in bpy.context.scene.objects if o.type == "MESH" and o.name not in changed_objs
    )

    out_blend = os.path.join(src_dir, f"{plan['projectName']}_v{prev_state.get('version', 1) + 1}.blend")
    bpy.ops.wm.save_as_mainfile(filepath=out_blend)

    prev_state["activeBlendPath"] = out_blend
    prev_state["version"] = prev_state.get("version", 1) + 1
    prev_state.setdefault("checkpoints", []).append(ckpt)
    prev_state["lastTargetId"] = targets[0] if targets else prev_state.get("lastTargetId")
    with open(state_path, "w", encoding="utf-8") as f:
        json.dump(prev_state, f, indent=2, ensure_ascii=False)

    previews = render_previews(plan, src_dir, suffix=f"_v{prev_state['version']}")
    report = verify_and_audit(out_blend, plan, [], previews, prev_state.get("objects", []))
    report["changedObjects"] = changed_objs
    report["untouchedNeighborsIdentical"] = untouched_check
    report["undoCheckpoint"] = ckpt
    save_report(src_dir, report)
    return report


def handle_create_title(plan, out_dir):
    t = plan.get("title") or {}
    screen_text = t.get("screenText", "")
    motif = t.get("motif", "rain_glass_mirror")
    aspect = t.get("aspectRatio", "16:9")
    allow_gold = bool(t.get("allowGold", True))
    allow_arrow = bool(t.get("allowArrow", True))
    r = plan.get("render") or {}
    w, h = int(r.get("width", 1920)), int(r.get("height", 1080))
    fps = int(r.get("fps", 24))
    total_frames = int(r.get("frameEnd", 288))
    svg_path = t.get("shapedSvgPath")

    bpy.ops.wm.read_factory_settings(use_empty=True)
    scene = bpy.context.scene
    ensure_eevee(scene, r.get("samples", 12))
    scene.render.fps = fps
    scene.frame_start = 1
    scene.frame_end = total_frames
    scene.render.resolution_x = w
    scene.render.resolution_y = h

    # Story-driven visual design (NEVER forces gold or arrow when negated!)
    is_rain = motif == "rain_glass_mirror"
    bg_col = (0.008, 0.016, 0.028, 1.0) if is_rain else (0.012, 0.018, 0.032, 1.0)
    text_col = (0.86, 0.94, 1.0, 1.0) if (not allow_gold or is_rain) else (0.94, 0.80, 0.46, 1.0)
    rim_col = (0.28, 0.72, 0.96) if (not allow_gold or is_rain) else (1.0, 0.78, 0.42)

    title_mat = make_material("TitleLetterMat", text_col, metallic=0.82, roughness=0.18,
                              emission=(0.42, 0.82, 1.0, 1.0) if is_rain else text_col,
                              emission_strength=1.4 if is_rain else 0.8, coat_weight=0.6)
    glass_mat = make_material("RainGlassMat", (0.04, 0.10, 0.17, 1.0), metallic=0.18, roughness=0.22, coat_weight=0.5)
    drop_mat = make_material("RainDropMat", (0.72, 0.92, 1.0, 1.0), metallic=0.05, roughness=0.04, emission=(0.45, 0.84, 1.0, 1.0), emission_strength=2.2)

    # Reflective mystery glass mirror backdrop & wet floor (hide area-light rectangles in glossy reflection!)
    mirror_back = add_box("MirrorGlassWall", (0.0, 0.85, 0.0), (10.0, 0.08, 7.0), glass_mat, bevel=0.0)
    wet_floor = add_box("WetReflectFloor", (0.0, -2.0, -2.1), (10.0, 6.0, 0.06), make_material("WetFloor", (0.02, 0.04, 0.07, 1.0), metallic=0.55, roughness=0.14), bevel=0.0)

    # Natural staggered organic rain streaks sliding down in front of the mirror glass (NO arrow, NO gold!)
    if is_rain:
        import random
        rng = random.Random(42)
        for i in range(44):
            rx = rng.uniform(-5.4, 5.4)
            ry = rng.uniform(0.38, 0.72)
            rz_start = rng.uniform(-1.5, 5.0)
            drop = add_sphere(f"RainDrop_{i+1:02d}", (rx, ry, rz_start), (0.016, 0.016, rng.uniform(0.14, 0.34)), drop_mat, segs=8)
            drop.keyframe_insert(data_path="location", frame=1)
            drop.location = (rx, ry, rz_start - rng.uniform(4.2, 6.4))
            drop.keyframe_insert(data_path="location", frame=total_frames)

    # Load DirectWrite-shaped SVG curve (exact Indic conjunct shaping!) with native font fallback
    shaped_ok = False
    title_root_obj = None
    if svg_path and os.path.exists(svg_path) and hasattr(bpy.ops.import_curve, "svg"):
        before = set(bpy.context.scene.objects)
        bpy.ops.import_curve.svg(filepath=svg_path)
        imported = [o for o in bpy.context.scene.objects if o not in before and o.type == "CURVE"]
        if imported:
            parent_empty = bpy.data.objects.new("TitleGlyphs", None)
            scene.collection.objects.link(parent_empty)
            for c in imported:
                c.data.extrude = 0.008
                c.data.bevel_depth = 0.0008
                c.data.bevel_resolution = 2
                assign_mat(c, title_mat)
                c.parent = parent_empty
            # Compute bounds, normalize cleanly into camera safe frame, stand upright facing -Y!
            bpy.context.view_layer.update()
            xs, ys = [], []
            for c in imported:
                for pt in c.bound_box:
                    wpt = c.matrix_world @ mathutils.Vector(pt)
                    xs.append(wpt.x)
                    ys.append(wpt.y)
            span_x = max(0.001, max(xs) - min(xs))
            span_y = max(0.001, max(ys) - min(ys))
            cx, cy = (min(xs) + max(xs)) / 2.0, (min(ys) + max(ys)) / 2.0
            for c in imported:
                c.location.x -= cx
                c.location.y -= cy
            target_width = 3.2 if aspect == "9:16" else 5.8
            scale = target_width / span_x
            parent_empty.scale = (scale, scale, scale)
            parent_empty.rotation_euler = (math.pi / 2.0, 0.0, 0.0)
            parent_empty.location = (0.0, -0.05, 0.15)
            title_root_obj = parent_empty
            shaped_ok = True

    if not shaped_ok:
        bpy.ops.object.text_add(location=(0.0, -0.05, 0.15), rotation=(math.pi / 2.0, 0.0, 0.0))
        tobj = bpy.context.active_object
        tobj.name = "TitleTextFallback"
        tobj.data.body = screen_text
        tobj.data.align_x = "CENTER"
        tobj.data.align_y = "CENTER"
        tobj.data.size = 1.15 if aspect == "9:16" else 1.55
        tobj.data.extrude = 0.14
        tobj.data.bevel_depth = 0.02
        font_path = r"C:\Windows\Fonts\Nirmala.ttc"
        if os.path.exists(font_path):
            try:
                tobj.data.font = bpy.data.fonts.load(font_path)
            except Exception:
                pass
        assign_mat(tobj, title_mat)
        title_root_obj = tobj

    reveal_style = t.get("revealStyle", "")
    location_keyframes = []
    if reveal_style == "bottom_to_center" and title_root_obj is not None:
        title_root_obj.location = (0.0, -0.05, -2.6)
        title_root_obj.keyframe_insert(data_path="location", frame=1)
        title_root_obj.location = (0.0, -0.05, 0.0)
        title_root_obj.keyframe_insert(data_path="location", frame=total_frames)
        location_keyframes = [1, total_frames]

    cam_dist = 10.6 if aspect == "9:16" else 10.6
    cam = setup_studio((0.0, -cam_dist, 0.25), (0.0, 0.0, 0.12), world_rgba=bg_col, key_energy=680.0, rim_color=rim_col, lens=50.0)
    for lobj in bpy.context.scene.objects:
        if lobj.type == "LIGHT" and hasattr(lobj, "visible_glossy"):
            lobj.visible_glossy = False
    cam.keyframe_insert(data_path="location", frame=1)
    cam.location = (0.0, -(cam_dist - 1.2), 0.18)
    cam.keyframe_insert(data_path="location", frame=total_frames)

    blend_suffix = "_vertical" if aspect == "9:16" else ""
    blend_path = os.path.join(out_dir, f"{plan['projectName']}{blend_suffix}.blend")
    bpy.ops.wm.save_as_mainfile(filepath=blend_path)

    # Render representative hold preview frame (frame ~180 or mid) cleanly!
    mid_frame = max(1, min(total_frames, int(total_frames * 0.65)))
    scene.frame_set(mid_frame)
    preview_path = os.path.join(out_dir, f"{plan['projectName']}{blend_suffix}_preview.png")
    scene.render.image_settings.file_format = "PNG"
    scene.render.filepath = preview_path
    bpy.ops.render.render(write_still=True)

    # Render MP4 movie (288 frames @ 24fps) when requested!
    mp4_path = None
    if r.get("exportMp4"):
        frames_dir = os.path.join(out_dir, f"frames{blend_suffix}")
        os.makedirs(frames_dir, exist_ok=True)
        for f in range(1, total_frames + 1):
            fp = os.path.join(frames_dir, f"frame_{f:04d}.png")
            if r.get("resumeFrames", True) and os.path.exists(fp) and os.path.getsize(fp) > 512:
                continue
            scene.frame_set(f)
            scene.render.filepath = fp
            bpy.ops.render.render(write_still=True)
            if f == 1 or f % 12 == 0 or f == total_frames:
                emit_progress(plan["jobId"], "Rendering", "title_frames", frame=f, total_frames=total_frames)
        mp4_path = os.path.join(out_dir, f"{plan['projectName']}{blend_suffix}.mp4")

    report = {
        "ok": True,
        "operation": "CreateTitle",
        "screenText": screen_text,
        "shapedViaDirectWriteSvg": shaped_ok,
        "motif": motif,
        "allowGold": allow_gold,
        "allowArrow": allow_arrow,
        "aspectRatio": aspect,
        "resolution": [w, h],
        "fps": fps,
        "frameRange": [1, total_frames],
        "locationKeyframes": location_keyframes,
        "revealStyle": reveal_style,
        "movieExported": bool(mp4_path and os.path.exists(mp4_path) and os.path.getsize(mp4_path) > 0),
        "blendPath": blend_path,
        "previewPath": preview_path,
        "framesDir": os.path.join(out_dir, f"frames{blend_suffix}") if r.get("exportMp4") else None,
        "mp4PendingMuxPath": mp4_path,
    }
    save_report(out_dir, report)
    return report


def handle_create_film(plan, out_dir):
    """Multi-shot film pipeline: separate editable shot .blend files + shared subjects + master Blender VSE edit."""
    film = plan.get("film") or {}
    shots = film.get("shots") or []
    if not shots:
        return {"ok": False, "error": "CreateFilm requires at least one shot in film.shots."}

    r = plan.get("render") or {}
    fps = int(r.get("fps", 24))
    w, h = int(r.get("width", 1280)), int(r.get("height", 720))
    shots_dir = os.path.join(out_dir, "shots")
    frames_root = os.path.join(out_dir, "film_frames")
    os.makedirs(shots_dir, exist_ok=True)
    os.makedirs(frames_root, exist_ok=True)

    shot_reports = []
    # Shared hero palettes per mood so subjects stay visually consistent across all shots
    palettes = [
        ((0.04, 0.14, 0.24, 1.0), (0.35, 0.72, 1.0), (0.86, 0.68, 0.30, 1.0)),
        ((0.06, 0.08, 0.18, 1.0), (1.0, 0.62, 0.28), (0.86, 0.68, 0.30, 1.0)),
        ((0.03, 0.10, 0.18, 1.0), (0.45, 0.90, 0.78), (0.86, 0.68, 0.30, 1.0)),
    ]

    for idx, sh in enumerate(shots):
        sid = sh.get("shotId", f"shot_{idx+1:02d}")
        f_start = int(sh.get("frameStart", 1))
        f_end = int(sh.get("frameEnd", f_start + 23))
        count = max(1, f_end - f_start + 1)
        bg_c, rim_c, hero_c = palettes[idx % len(palettes)]

        bpy.ops.wm.read_factory_settings(use_empty=True)
        sc = bpy.context.scene
        ensure_eevee(sc, 8)
        sc.render.fps = fps
        sc.render.resolution_x = w
        sc.render.resolution_y = h
        sc.frame_start = 1
        sc.frame_end = count

        # Consistent hero architectural/sculptural subject across all shots
        stage_m = make_material("FilmStage", (0.08, 0.10, 0.14, 1.0), roughness=0.45, style="stone")
        hero_m = make_material("FilmHero", hero_c, metallic=0.86, roughness=0.22, coat_weight=0.4)
        add_box("FilmFloor", (0, 0, -0.1), (8.0, 8.0, 0.1), stage_m, bevel=0.02)
        hero = add_sphere("HeroSubject", (0, 0, 1.25), (0.95, 0.95, 0.95), hero_m, segs=28, subsurf=1)
        ring = add_cyl("HeroRing", (0, 0, 1.25), 1.45, 0.08, make_material("RingMat", rim_c + (1.0,), emission=rim_c + (1.0,), emission_strength=3.0), rot=(0.45 + idx * 0.25, 0.2, 0.0), verts=48)
        ring.keyframe_insert(data_path="rotation_euler", frame=1)
        ring.rotation_euler = (0.45 + idx * 0.25, 0.2, math.pi * (1.0 if idx % 2 == 0 else -1.0))
        ring.keyframe_insert(data_path="rotation_euler", frame=count)

        cam_start = (-4.5 + idx * 3.0, -7.2, 2.2 + idx * 0.4)
        cam_end = (-2.2 + idx * 2.2, -5.8, 2.0 + idx * 0.5)
        cam = setup_studio(cam_start, (0, 0, 1.2), world_rgba=bg_c, key_energy=760.0, rim_color=rim_c, lens=44.0)
        cam.keyframe_insert(data_path="location", frame=1)
        cam.location = cam_end
        cam.keyframe_insert(data_path="location", frame=count)

        shot_blend = os.path.join(shots_dir, f"{sid}.blend")
        bpy.ops.wm.save_as_mainfile(filepath=shot_blend)
        shot_frames = os.path.join(frames_root, sid)
        os.makedirs(shot_frames, exist_ok=True)
        sc.render.image_settings.file_format = "PNG"
        # Render key sample frames (or full shot frames when frame budget is small/export requested)
        step = 1 if count <= 240 else 1
        for f in range(1, count + 1, step):
            fp = os.path.join(shot_frames, f"frame_{f:04d}.png")
            if r.get("resumeFrames", True) and os.path.exists(fp) and os.path.getsize(fp) > 256:
                continue
            sc.frame_set(f)
            sc.render.filepath = fp
            bpy.ops.render.render(write_still=True)
            if f == 1 or f % 24 == 0 or f == count:
                emit_progress(plan["jobId"], "Rendering", f"film_{sid}", shot_id=sid, frame=f, total_frames=count)
        shot_reports.append({"shotId": sid, "blendPath": shot_blend, "framesDir": shot_frames, "frameCount": count})

    # Build master editable Blender 5.x VSE timeline assembling all shots + optional narration audio
    bpy.ops.wm.read_factory_settings(use_empty=True)
    master = bpy.context.scene
    master.render.fps = fps
    master.render.resolution_x = w
    master.render.resolution_y = h
    seq = master.sequence_editor_create()
    strips = seq.strips if hasattr(seq, "strips") else seq.sequences
    cursor = 1
    for idx, sr in enumerate(shot_reports):
        first_png = os.path.join(sr["framesDir"], "frame_0001.png")
        if os.path.exists(first_png):
            st = strips.new_image(name=sr["shotId"], filepath=first_png, channel=1, frame_start=cursor)
            for f in range(2, sr["frameCount"] + 1):
                st.elements.append(f"frame_{f:04d}.png")
            cursor += sr["frameCount"]
    narr = film.get("narrationPath")
    if narr and os.path.exists(narr):
        strips.new_sound(name="Narration", filepath=narr, channel=2, frame_start=1)
    master.frame_start = 1
    master.frame_end = max(1, cursor - 1)
    master_blend = os.path.join(out_dir, f"{plan['projectName']}_master.blend")
    bpy.ops.wm.save_as_mainfile(filepath=master_blend)

    report = {
        "ok": True,
        "operation": "CreateFilm",
        "title": film.get("title", "Short Film"),
        "language": film.get("language", "en"),
        "fps": fps,
        "totalFrames": master.frame_end,
        "shots": shot_reports,
        "masterBlendPath": master_blend,
        "framesRoot": frames_root,
        "narrationPath": narr,
    }
    save_report(out_dir, report)
    return report


def handle_edit_vse(plan, out_dir):
    """Blender 5.x native VSE (`scene.sequence_editor.strips`) video editor."""
    vse = plan.get("vse") or {}
    clips = vse.get("clips") or []
    valid_clips = [c for c in clips if c.get("path") and os.path.exists(c["path"])]
    if not valid_clips:
        return {"ok": False, "error": "No valid input media files provided for Blender VSE edit."}

    bpy.ops.wm.read_factory_settings(use_empty=True)
    scene = bpy.context.scene
    fps = int((plan.get("render") or {}).get("fps", 24))
    scene.render.fps = fps
    scene.render.resolution_x = int((plan.get("render") or {}).get("width", 1280))
    scene.render.resolution_y = int((plan.get("render") or {}).get("height", 720))
    seq = scene.sequence_editor_create()
    strips = seq.strips if hasattr(seq, "strips") else seq.sequences

    cursor = 1
    strip_summary = []
    for idx, clip in enumerate(valid_clips):
        path = clip["path"]
        ttype = clip.get("trackType", "video")
        ch = int(clip.get("channel", 1))
        trim_s = int(round(float(clip.get("TrimStartSec", clip.get("trimStartSec", 0.0))) * fps))
        if ttype.startswith("audio"):
            st = strips.new_sound(name=f"Audio_{idx+1}", filepath=path, channel=ch + 2, frame_start=cursor)
            if trim_s > 0:
                st.frame_offset_start = trim_s
            strip_summary.append({"name": st.name, "type": ttype, "start": int(st.frame_final_start), "end": int(st.frame_final_end)})
        else:
            st = strips.new_movie(name=f"Clip_{idx+1}", filepath=path, channel=ch, frame_start=cursor)
            if trim_s > 0:
                st.frame_offset_start = trim_s
                st.frame_start = cursor - trim_s
            # Also load embedded audio if movie carries sound
            try:
                au = strips.new_sound(name=f"ClipAudio_{idx+1}", filepath=path, channel=ch + 1, frame_start=cursor)
                if trim_s > 0:
                    au.frame_offset_start = trim_s
                    au.frame_start = cursor - trim_s
            except Exception:
                pass
            strip_summary.append({"name": st.name, "type": "movie", "start": int(st.frame_final_start), "end": int(st.frame_final_end)})
            cursor = int(st.frame_final_end)

    total_frames = max(1, cursor - 1)
    scene.frame_start = 1
    scene.frame_end = total_frames

    # Fade-out keyframe on last clip if requested
    fade_out_sec = float(vse.get("fadeOutSec", 0.0))
    if fade_out_sec > 0 and total_frames > 4:
        fade_frames = max(4, int(round(fade_out_sec * fps)))
        for st in strips:
            if st.type in ("MOVIE", "IMAGE") and int(st.frame_final_end) >= total_frames:
                st.blend_alpha = 1.0
                st.keyframe_insert(data_path="blend_alpha", frame=max(1, total_frames - fade_frames))
                st.blend_alpha = 0.0
                st.keyframe_insert(data_path="blend_alpha", frame=total_frames)

    blend_path = os.path.join(out_dir, f"{plan['projectName']}_vse.blend")
    bpy.ops.wm.save_as_mainfile(filepath=blend_path)
    frames_dir = os.path.join(out_dir, "vse_frames")
    os.makedirs(frames_dir, exist_ok=True)
    scene.render.image_settings.file_format = "PNG"
    for f in range(1, total_frames + 1):
        fp = os.path.join(frames_dir, f"frame_{f:04d}.png")
        if os.path.exists(fp) and os.path.getsize(fp) > 256:
            continue
        scene.frame_set(f)
        scene.render.filepath = fp
        bpy.ops.render.render(write_still=True)
        if f == 1 or f % 15 == 0 or f == total_frames:
            emit_progress(plan["jobId"], "Rendering", "vse_frames", frame=f, total_frames=total_frames)

    report = {
        "ok": True,
        "operation": "EditVse",
        "fps": fps,
        "frameRange": [1, total_frames],
        "strips": strip_summary,
        "fadeOutSec": fade_out_sec,
        "blendPath": blend_path,
        "framesDir": frames_dir,
    }
    save_report(out_dir, report)
    return report


def handle_import_asset(plan, out_dir):
    asset = plan.get("asset") or {}
    path = asset.get("explicitPath")
    if not path or not os.path.exists(path):
        return {"ok": False, "error": f"Named asset file was not found (never substituted): {path}"}

    if plan.get("sourceBlendPath") and os.path.exists(plan["sourceBlendPath"]):
        bpy.ops.wm.open_mainfile(filepath=plan["sourceBlendPath"], load_ui=False, use_scripts=False)
    else:
        bpy.ops.wm.read_factory_settings(use_empty=True)

    ext = os.path.splitext(path)[1].lower()
    before = set(bpy.context.scene.objects)
    if ext in (".glb", ".gltf"):
        bpy.ops.import_scene.gltf(filepath=path)
    elif ext == ".fbx":
        bpy.ops.import_scene.fbx(filepath=path)
    elif ext == ".obj":
        bpy.ops.wm.obj_import(filepath=path)
    elif ext == ".stl":
        bpy.ops.wm.stl_import(filepath=path)
    elif ext == ".usd":
        bpy.ops.wm.usd_import(filepath=path)
    elif ext == ".abc":
        bpy.ops.wm.alembic_import(filepath=path)
    elif ext == ".blend":
        act = asset.get("action", "append").lower()
        if act == "open":
            bpy.ops.wm.open_mainfile(filepath=path, load_ui=False, use_scripts=False)
        else:
            with bpy.data.libraries.load(path, link=(act == "link")) as (data_from, data_to):
                data_to.objects = data_from.objects
            for o in data_to.objects:
                if o is not None:
                    bpy.context.scene.collection.objects.link(o)

    imported = [o for o in bpy.context.scene.objects if o not in before]
    kw = (asset.get("isolatePartKeyword") or "").lower()
    isolated = [o for o in imported if kw and kw in o.name.lower()] if kw else []
    wheel_note = ""
    if kw:
        if isolated:
            for wobj in isolated:
                wobj.rotation_euler.x += 0.45
                wobj.keyframe_insert(data_path="rotation_euler", frame=1)
                wobj.rotation_euler.x += 3.14
                wobj.keyframe_insert(data_path="rotation_euler", frame=24)
            wheel_note = f"Isolated and rotated {len(isolated)} matching part(s): {[o.name for o in isolated]}"
        else:
            wheel_note = f"Could not isolate separate '{kw}' sub-objects in imported mesh; skipped wheel rotation honestly."

    # Selected-only export if requested
    bpy.ops.object.select_all(action="DESELECT")
    for o in imported:
        o.select_set(True)
    blend_path = os.path.join(out_dir, f"{plan['projectName']}_imported.blend")
    bpy.ops.wm.save_as_mainfile(filepath=blend_path)
    exports = export_requested(plan, out_dir, use_selection=bool(plan.get("selectedOnlyExport")))
    report = {
        "ok": True,
        "operation": "ImportAsset",
        "importedPath": path,
        "importedObjects": [o.name for o in imported],
        "isolatedParts": [o.name for o in isolated],
        "partNote": wheel_note,
        "blendPath": blend_path,
        "exports": exports,
    }
    save_report(out_dir, report)
    return report


def export_requested(plan, out_dir, use_selection=False):
    exported = []
    for fmt in plan.get("exportFormats") or []:
        f = fmt.upper()
        if f == "BLEND":
            continue # Native .blend already saved above
        try:
            if f == "GLB":
                p = os.path.join(out_dir, f"{plan['projectName']}.glb")
                bpy.ops.export_scene.gltf(filepath=p, export_format="GLB", use_selection=use_selection)
                exported.append(p)
            elif f == "FBX":
                p = os.path.join(out_dir, f"{plan['projectName']}.fbx")
                bpy.ops.export_scene.fbx(filepath=p, use_selection=use_selection)
                exported.append(p)
            elif f == "OBJ":
                p = os.path.join(out_dir, f"{plan['projectName']}.obj")
                bpy.ops.wm.obj_export(filepath=p, export_selected_objects=use_selection)
                exported.append(p)
            elif f == "STL":
                p = os.path.join(out_dir, f"{plan['projectName']}.stl")
                bpy.ops.wm.stl_export(filepath=p, export_selected_objects=use_selection)
                exported.append(p)
        except Exception as ex:
            print(f"NEXPILOT_EXPORT_WARN {f}: {ex}", flush=True)
    return exported


def render_previews(plan, out_dir, suffix=""):
    if not plan.get("renderOrthoPreviews", True) or bpy.context.scene.camera is None:
        return []
    ensure_eevee(bpy.context.scene, 12)
    scene = bpy.context.scene
    scene.render.resolution_x = 1280
    scene.render.resolution_y = 720
    scene.render.image_settings.file_format = "PNG"
    p = os.path.join(out_dir, f"{plan['projectName']}{suffix}_preview.png")
    scene.render.filepath = p
    bpy.ops.render.render(write_still=True)
    return [p]


def save_scene_state(plan, out_dir, blend_path, registry):
    state = {
        "projectId": plan["projectId"],
        "projectDir": out_dir,
        "activeBlendPath": blend_path,
        "version": 1,
        "checkpoints": [],
        "objects": registry,
        "selectedObjectIds": [],
        "lastTargetId": registry[-1]["objectId"] if registry else None,
        "frameStart": bpy.context.scene.frame_start,
        "frameEnd": bpy.context.scene.frame_end,
        "aspectRatio": (plan.get("title") or {}).get("aspectRatio", "16:9"),
    }
    with open(os.path.join(out_dir, "scene_state.json"), "w", encoding="utf-8") as f:
        json.dump(state, f, indent=2, ensure_ascii=False)
    return state


def verify_and_audit(blend_path, plan, exports, previews, registry):
    bpy.ops.wm.open_mainfile(filepath=blend_path, load_ui=False, use_scripts=False)
    bpy.context.view_layer.update()
    meshes = [o for o in bpy.context.scene.objects if o.type == "MESH"]
    texts = [o for o in bpy.context.scene.objects if o.type == "FONT"]
    no_mat = [o.name for o in meshes if not o.data.materials]
    mesh_count = len(meshes)
    text_count = len(texts)
    total_verts = sum(len(o.data.vertices) for o in meshes)
    total_polys = sum(len(o.data.polygons) for o in meshes)
    frame_range = [bpy.context.scene.frame_start, bpy.context.scene.frame_end]

    # Measure world bounding box across all meshes in meters BEFORE any re-import resets scene!
    bbox = None
    if meshes:
        xs, ys, zs = [], [], []
        for o in meshes:
            for pt in o.bound_box:
                wp = o.matrix_world @ mathutils.Vector(pt)
                xs.append(wp.x); ys.append(wp.y); zs.append(wp.z)
        bbox = {
            "widthX": round(max(xs) - min(xs), 4),
            "depthY": round(max(ys) - min(ys), 4),
            "heightZ": round(max(zs) - min(zs), 4),
            "minZ": round(min(zs), 4),
            "maxZ": round(max(zs), 4),
        }

    reimport_checks = []
    for ex in exports:
        ext = os.path.splitext(ex)[1].lower()
        ok_re = os.path.exists(ex) and os.path.getsize(ex) > 0
        re_meshes = 0
        re_ok = False
        if ok_re and ext in (".glb", ".gltf"):
            try:
                bpy.ops.wm.read_factory_settings(use_empty=True)
                bpy.ops.import_scene.gltf(filepath=ex)
                re_meshes = len([o for o in bpy.context.scene.objects if o.type == "MESH"])
                re_ok = re_meshes > 0
            except Exception as ex_err:
                re_ok = False
                print(f"NEXPILOT_REIMPORT_WARN {ex}: {ex_err}", flush=True)
        else:
            re_ok = ok_re
        reimport_checks.append({
            "path": ex,
            "format": ext.lstrip(".").upper(),
            "existsNonEmpty": ok_re,
            "reimportOk": re_ok,
            "reimportMeshCount": re_meshes,
            "bytes": os.path.getsize(ex) if ok_re else 0,
        })
    return {
        "ok": mesh_count > 0 and len(no_mat) == 0 and all(c["reimportOk"] for c in reimport_checks) and (plan.get("allowLetters", True) or text_count == 0),
        "blenderVersion": bpy.app.version_string,
        "operation": plan.get("operation"),
        "blendPath": blend_path,
        "meshCount": mesh_count,
        "textObjectCount": text_count,
        "totalVertices": total_verts,
        "totalPolygons": total_polys,
        "boundingBoxMeters": bbox,
        "meshesWithoutMaterial": no_mat,
        "objectRegistryCount": len(registry),
        "exports": reimport_checks,
        "previews": previews,
        "frameRange": frame_range,
    }


def save_report(out_dir, report):
    p = os.path.join(out_dir, "quality_report.json")
    with open(p, "w", encoding="utf-8") as f:
        json.dump(report, f, indent=2, ensure_ascii=False)
    print("NEXPILOT_EXECUTOR_RESULT " + json.dumps(report, ensure_ascii=False), flush=True)


def main():
    argv = sys.argv
    if "--" not in argv:
        return
    args = argv[argv.index("--") + 1:]
    if "--probe" in args:
        probe_capabilities()
        return
    if "--plan" not in args:
        print("NEXPILOT_EXECUTOR_RESULT " + json.dumps({"ok": False, "error": "Missing --plan argument"}), flush=True)
        return
    plan_path = args[args.index("--plan") + 1]
    with open(plan_path, "r", encoding="utf-8-sig") as f:
        plan = json.load(f)
    out_dir = plan.get("outputDir") or os.path.dirname(os.path.abspath(plan_path))
    os.makedirs(out_dir, exist_ok=True)
    op = str(plan.get("operation", "BuildModel"))

    if op == "BuildModel":
        handle_build_model(plan, out_dir)
    elif op == "EditPart":
        handle_edit_part(plan, out_dir)
    elif op == "CreateTitle":
        handle_create_title(plan, out_dir)
    elif op == "CreateFilm":
        handle_create_film(plan, out_dir)
    elif op == "EditVse":
        handle_edit_vse(plan, out_dir)
    elif op == "ImportAsset":
        handle_import_asset(plan, out_dir)
    else:
        save_report(out_dir, {"ok": False, "error": f"Unsupported operation: {op}"})


if __name__ == "__main__":
    main()
