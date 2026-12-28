"""
NexPilot Blender Studio Automation Workflow (Blender 3.x / 4.x / 5.x)
--------------------------------------------------------------------
Safe, deterministic, high-precision multi-stage workflow inspired by the capabilities
demonstrated in https://www.youtube.com/watch?v=OjzyWGZms_0 (sculpted organic dragon head
with Voronoi scale PBR + slit-pupil eyes + swept ridged horns, armored knight with real
11-bone Armature + 32-frame walk cycle + cape & broadsword, non-destructive edits, and
automated JSON quality audits).

Runs directly inside local Blender via bpy + bmesh + math/mathutils (no private third-party
app automation or forbidden OS/network calls in generated scene scripts).

Usage (headless):
  blender --background --python tools/blender_studio_workflow.py -- --preset dragon --out-dir ./out
  blender --background --python tools/blender_studio_workflow.py -- --preset knight_rig --out-dir ./out
  blender --background --python tools/blender_studio_workflow.py -- --edit ./out/dragon.blend --prompt "royal emerald shiny metallic rim light" --out-dir ./out_edit
"""

import json
import math
import os
import sys
import bpy
import bmesh
import mathutils


def parse_args():
    argv = sys.argv
    if "--" not in argv:
        return {"preset": "dragon", "edit": "", "prompt": "", "out_dir": os.getcwd(), "res": "1280x720"}
    args = argv[argv.index("--") + 1:]
    cfg = {"preset": "dragon", "edit": "", "prompt": "", "out_dir": os.getcwd(), "res": "1280x720"}
    i = 0
    while i < len(args):
        key = args[i]
        val = args[i + 1] if i + 1 < len(args) else ""
        if key == "--preset":
            cfg["preset"] = val.strip().lower()
            i += 2
        elif key == "--edit":
            cfg["edit"] = val.strip()
            i += 2
        elif key == "--prompt":
            cfg["prompt"] = val.strip()
            i += 2
        elif key == "--out-dir":
            cfg["out_dir"] = val.strip()
            i += 2
        elif key == "--res":
            cfg["res"] = val.strip()
            i += 2
        else:
            i += 1
    return cfg


def ensure_eevee(scene):
    for eng in ("BLENDER_EEVEE", "BLENDER_EEVEE_NEXT"):
        try:
            scene.render.engine = eng
            break
        except Exception:
            pass
    try:
        scene.view_settings.view_transform = "AgX"
    except Exception:
        pass
    try:
        scene.view_settings.look = "AgX - Medium High Contrast"
    except Exception:
        pass


def enable_nodes(datablock):
    # Blender 5.0+ deprecates assigning use_nodes=True because nodes are always active.
    if bpy.app.version < (5, 0, 0) and hasattr(datablock, "use_nodes") and not datablock.use_nodes:
        datablock.use_nodes = True


def make_pbr_mat(
    name,
    rgba,
    metallic=0.0,
    roughness=0.4,
    emission=None,
    emission_strength=2.6,
    coat_weight=0.0,
    noise_scale=0.0,
    noise_strength=0.14,
    scale_voronoi=0.0,
    voronoi_strength=0.28,
    color_variation=None,
):
    mat = bpy.data.materials.new(name=name)
    enable_nodes(mat)
    nt = mat.node_tree
    bsdf = nt.nodes.get("Principled BSDF")
    if bsdf is None:
        return mat
    bsdf.inputs["Base Color"].default_value = rgba
    bsdf.inputs["Metallic"].default_value = metallic
    bsdf.inputs["Roughness"].default_value = roughness
    if coat_weight > 0.0 and "Coat Weight" in bsdf.inputs:
        bsdf.inputs["Coat Weight"].default_value = coat_weight
        if "Coat Roughness" in bsdf.inputs:
            bsdf.inputs["Coat Roughness"].default_value = 0.18
    if emission is not None and "Emission Color" in bsdf.inputs:
        bsdf.inputs["Emission Color"].default_value = emission
        if "Emission Strength" in bsdf.inputs:
            bsdf.inputs["Emission Strength"].default_value = emission_strength

    # Optional procedural Voronoi dragon scales + subtle micro-noise bump & color richness
    tex_coord = None
    last_normal = None
    if scale_voronoi > 0.0 or noise_scale > 0.0:
        tex_coord = nt.nodes.new("ShaderNodeTexCoord")

    if scale_voronoi > 0.0 and "Normal" in bsdf.inputs:
        mapping = nt.nodes.new("ShaderNodeMapping")
        mapping.inputs["Scale"].default_value = (1.0, 1.35, 1.0)
        nt.links.new(tex_coord.outputs["Object"], mapping.inputs["Vector"])

        vor = nt.nodes.new("ShaderNodeTexVoronoi")
        vor.feature = "DISTANCE_TO_EDGE"
        vor.inputs["Scale"].default_value = scale_voronoi
        vor.inputs["Randomness"].default_value = 0.72
        nt.links.new(mapping.outputs["Vector"], vor.inputs["Vector"])

        ramp = nt.nodes.new("ShaderNodeValToRGB")
        ramp.color_ramp.elements[0].position = 0.02
        ramp.color_ramp.elements[0].color = (0.0, 0.0, 0.0, 1.0)
        ramp.color_ramp.elements[1].position = 0.28
        ramp.color_ramp.elements[1].color = (1.0, 1.0, 1.0, 1.0)
        nt.links.new(vor.outputs["Distance"], ramp.inputs["Fac"])

        if color_variation is not None:
            mix = nt.nodes.new("ShaderNodeMix")
            mix.data_type = "RGBA"
            mix.inputs["A"].default_value = color_variation
            mix.inputs["B"].default_value = rgba
            nt.links.new(ramp.outputs["Color"], mix.inputs["Factor"])
            nt.links.new(mix.outputs["Result"], bsdf.inputs["Base Color"])

        vbump = nt.nodes.new("ShaderNodeBump")
        vbump.inputs["Strength"].default_value = voronoi_strength
        vbump.inputs["Distance"].default_value = 0.035
        nt.links.new(ramp.outputs["Color"], vbump.inputs["Height"])
        last_normal = vbump.outputs["Normal"]
        nt.links.new(last_normal, bsdf.inputs["Normal"])

    if noise_scale > 0.0 and "Normal" in bsdf.inputs:
        noise = nt.nodes.new("ShaderNodeTexNoise")
        noise.inputs["Scale"].default_value = noise_scale
        noise.inputs["Detail"].default_value = 7.0
        noise.inputs["Roughness"].default_value = 0.62
        nt.links.new(tex_coord.outputs["Object"], noise.inputs["Vector"])

        nbump = nt.nodes.new("ShaderNodeBump")
        nbump.inputs["Strength"].default_value = noise_strength
        nbump.inputs["Distance"].default_value = 0.02
        nt.links.new(noise.outputs["Fac"], nbump.inputs["Height"])
        if last_normal is not None:
            nt.links.new(last_normal, nbump.inputs["Normal"])
        nt.links.new(nbump.outputs["Normal"], bsdf.inputs["Normal"])

    return mat


def assign(obj, mat):
    if obj.data.materials:
        obj.data.materials[0] = mat
    else:
        obj.data.materials.append(mat)


def smooth_obj(obj, subsurf=0):
    try:
        bpy.ops.object.select_all(action="DESELECT")
        obj.select_set(True)
        bpy.context.view_layer.objects.active = obj
        bpy.ops.object.shade_smooth()
        if subsurf > 0:
            mod = obj.modifiers.new("Subsurf", type="SUBSURF")
            mod.levels = subsurf
            mod.render_levels = subsurf
    except Exception:
        pass


def add_loft(name, rings, mat, cap_ends=True, subsurf=1, mirror_x=False):
    """Builds a smooth lofted organic mesh from a list of (center, rx, rz, ry_tilt) elliptical rings or explicit vertex rings."""
    mesh = bpy.data.meshes.new(name)
    bm = bmesh.new()
    loops = []
    for ring_pts in rings:
        verts = [bm.verts.new(p) for p in ring_pts]
        loops.append(verts)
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

    obj = bpy.data.objects.new(name, mesh)
    bpy.context.scene.collection.objects.link(obj)
    if mirror_x:
        mir = obj.modifiers.new("Mirror", type="MIRROR")
        mir.use_axis[0] = True
        mir.use_clip = True
    smooth_obj(obj, subsurf=subsurf)
    assign(obj, mat)
    return obj


def ellipse_ring(center, rx, rz, segs=24, pitch=0.0, top_pinch=0.0, bottom_flat=0.0, ridge_amp=0.0):
    cx, cy, cz = center
    cp, sp = math.cos(pitch), math.sin(pitch)
    pts = []
    for i in range(segs):
        a = (2.0 * math.pi * i) / segs
        ca, sa = math.cos(a), math.sin(a)
        r_mod = 1.0 + ridge_amp * math.cos(a * 6.0)
        x = rx * ca * r_mod
        z = rz * sa * r_mod
        if sa > 0.0 and top_pinch > 0.0:
            x *= (1.0 - top_pinch * sa)
        if sa < 0.0 and bottom_flat > 0.0:
            z *= (1.0 - bottom_flat * (-sa))
        # Rotate vertical offset slightly around X for natural pitch along spine/snout
        y_off = -z * sp
        z_off = z * cp
        pts.append((cx + x, cy + y_off, cz + z_off))
    return pts


def horiz_ring(center, rx, ry, segs=24, front_pinch=0.0):
    """Horizontal XY cross-section ring for vertical lofted armor/helmets stacked along Z."""
    cx, cy, cz = center
    pts = []
    for i in range(segs):
        a = (2.0 * math.pi * i) / segs
        ca, sa = math.cos(a), math.sin(a)
        x = rx * ca
        y = ry * sa
        if sa < 0.0 and front_pinch > 0.0:
            y *= (1.0 + front_pinch * (-sa))
            x *= (1.0 - front_pinch * 0.35 * (-sa))
        pts.append((cx + x, cy + y, cz))
    return pts


def add_curved_horn(name, ctrl_pts, radii, mat, segs=18, ridge_amp=0.09, ridge_freq=2.8):
    """Builds a seamless tapered, ridged curved horn along control points via cubic/linear interpolation."""
    samples = []
    steps_per_seg = 6
    total = (len(ctrl_pts) - 1) * steps_per_seg
    pts_v = [mathutils.Vector(p) for p in ctrl_pts]
    for s in range(total + 1):
        t = s / total
        pos_f = t * (len(pts_v) - 1)
        idx = min(int(pos_f), len(pts_v) - 2)
        u = pos_f - idx
        # Smoothstep interpolation between neighboring nodes (Catmull-Rom feel)
        p0 = pts_v[max(0, idx - 1)]
        p1 = pts_v[idx]
        p2 = pts_v[idx + 1]
        p3 = pts_v[min(len(pts_v) - 1, idx + 2)]
        u2 = u * u
        u3 = u2 * u
        pos = 0.5 * (
            (2.0 * p1)
            + (-p0 + p2) * u
            + (2.0 * p0 - 5.0 * p1 + 4.0 * p2 - p3) * u2
            + (-p0 + 3.0 * p1 - 3.0 * p2 + p3) * u3
        )
        r = radii[idx] * (1.0 - u) + radii[idx + 1] * u
        r *= (1.0 + ridge_amp * math.sin(s * ridge_freq) * (1.0 - t * 0.7))
        samples.append((pos, max(0.008, r)))

    rings = []
    for i, (pos, r) in enumerate(samples):
        if i == 0:
            tangent = (samples[1][0] - pos).normalized()
        elif i == len(samples) - 1:
            tangent = (pos - samples[-2][0]).normalized()
        else:
            tangent = (samples[i + 1][0] - samples[i - 1][0]).normalized()
        up = mathutils.Vector((0.0, 0.0, 1.0))
        if abs(tangent.dot(up)) > 0.92:
            up = mathutils.Vector((1.0, 0.0, 0.0))
        side = tangent.cross(up).normalized()
        norm = side.cross(tangent).normalized()
        ring = []
        for j in range(segs):
            ang = (2.0 * math.pi * j) / segs
            offset = (side * math.cos(ang) + norm * math.sin(ang)) * r
            v = pos + offset
            ring.append((v.x, v.y, v.z))
        rings.append(ring)
    return add_loft(name, rings, mat, cap_ends=True, subsurf=1)


def add_sphere(name, loc, scale, mat, subsurf=1, rot=(0.0, 0.0, 0.0), segs=28):
    bpy.ops.mesh.primitive_uv_sphere_add(segments=segs, ring_count=18, radius=1.0, location=(0.0, 0.0, 0.0))
    obj = bpy.context.active_object
    obj.name = name
    obj.scale = scale
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
    obj.location = loc
    obj.rotation_euler = rot
    smooth_obj(obj, subsurf=subsurf)
    assign(obj, mat)
    return obj


def add_box(name, loc, scale, mat, bevel=0.03, rot=(0.0, 0.0, 0.0)):
    bpy.ops.mesh.primitive_cube_add(location=(0.0, 0.0, 0.0))
    obj = bpy.context.active_object
    obj.name = name
    obj.scale = scale
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
    obj.location = loc
    obj.rotation_euler = rot
    if bevel > 0.0:
        mod = obj.modifiers.new("Bevel", type="BEVEL")
        mod.width = bevel
        mod.segments = 3
    smooth_obj(obj)
    assign(obj, mat)
    return obj


def add_cyl(name, loc, radius, depth, mat, rot=(0.0, 0.0, 0.0), verts=28):
    bpy.ops.mesh.primitive_cylinder_add(vertices=verts, radius=radius, depth=depth, location=loc, rotation=rot)
    obj = bpy.context.active_object
    obj.name = name
    smooth_obj(obj)
    assign(obj, mat)
    return obj


def add_torus(name, loc, major_r, minor_r, mat, rot=(0.0, 0.0, 0.0), maj_seg=48, min_seg=18):
    bpy.ops.mesh.primitive_torus_add(
        location=loc, rotation=rot, major_segments=maj_seg, minor_segments=min_seg,
        major_radius=major_r, minor_radius=minor_r
    )
    obj = bpy.context.active_object
    obj.name = name
    smooth_obj(obj)
    assign(obj, mat)
    return obj


def add_cone(name, loc, r1, r2, depth, mat, rot=(0.0, 0.0, 0.0), verts=20):
    bpy.ops.mesh.primitive_cone_add(vertices=verts, radius1=r1, radius2=r2, depth=depth, location=loc, rotation=rot)
    obj = bpy.context.active_object
    obj.name = name
    smooth_obj(obj)
    assign(obj, mat)
    return obj


def setup_studio(cam_loc, target, world_rgba=(0.010, 0.014, 0.026, 1.0), key_energy=760.0, rim_color=(1.0, 0.56, 0.24), lens=48.0):
    scene = bpy.context.scene
    ensure_eevee(scene)
    if scene.world is None:
        scene.world = bpy.data.worlds.new("StudioWorld")
    enable_nodes(scene.world)
    bg = scene.world.node_tree.nodes.get("Background")
    if bg:
        bg.inputs[0].default_value = world_rgba
        bg.inputs[1].default_value = 0.72

    def aim_obj(obj, tgt):
        d = mathutils.Vector((tgt[0] - obj.location.x, tgt[1] - obj.location.y, tgt[2] - obj.location.z))
        obj.rotation_euler = d.to_track_quat("-Z", "Y").to_euler()

    bpy.ops.object.light_add(type="AREA", location=(-4.6, -6.2, 4.8))
    key = bpy.context.active_object
    key.name = "KeyLight"
    key.data.energy = key_energy
    key.data.color = (1.0, 0.90, 0.76)
    key.data.size = 4.6
    aim_obj(key, target)

    bpy.ops.object.light_add(type="AREA", location=(5.2, -4.4, 2.8))
    fill = bpy.context.active_object
    fill.name = "FillLight"
    fill.data.energy = key_energy * 0.42
    fill.data.color = (0.72, 0.85, 1.0)
    fill.data.size = 4.2
    aim_obj(fill, target)

    bpy.ops.object.light_add(type="AREA", location=(0.8, 5.2, 4.6))
    rim = bpy.context.active_object
    rim.name = "RimLight"
    rim.data.energy = key_energy * 0.85
    rim.data.color = rim_color
    rim.data.size = 5.5
    aim_obj(rim, target)

    bpy.ops.object.camera_add(location=cam_loc)
    cam = bpy.context.active_object
    cam.name = "HeroCamera"
    cam.data.lens = lens
    aim_obj(cam, target)
    scene.camera = cam
    return cam


def build_dragon():
    bpy.ops.wm.read_factory_settings(use_empty=True)
    scales = make_pbr_mat(
        "DragonScales", (0.42, 0.055, 0.045, 1.0), color_variation=(0.14, 0.02, 0.02, 1.0),
        metallic=0.38, roughness=0.32, coat_weight=0.35,
        scale_voronoi=15.0, voronoi_strength=0.45, noise_scale=38.0, noise_strength=0.14,
    )
    armor_gold = make_pbr_mat(
        "DragonGoldPlates", (0.82, 0.58, 0.22, 1.0), color_variation=(0.45, 0.28, 0.09, 1.0),
        metallic=0.90, roughness=0.26, coat_weight=0.25,
        scale_voronoi=10.0, voronoi_strength=0.20, noise_scale=28.0, noise_strength=0.10,
    )
    horn_mat = make_pbr_mat(
        "ObsidianHorn", (0.13, 0.11, 0.10, 1.0),
        metallic=0.42, roughness=0.30, coat_weight=0.4,
        noise_scale=26.0, noise_strength=0.20,
    )
    eye_iris = make_pbr_mat(
        "DragonEyeIris", (1.0, 0.52, 0.04, 1.0),
        metallic=0.1, roughness=0.06, emission=(1.0, 0.42, 0.03, 1.0), emission_strength=6.0,
    )
    eye_pupil = make_pbr_mat("DragonPupil", (0.01, 0.01, 0.01, 1.0), metallic=0.2, roughness=0.05, coat_weight=0.8)
    mouth_dark = make_pbr_mat("MouthInterior", (0.16, 0.03, 0.03, 1.0), roughness=0.48, coat_weight=0.3)
    fang_mat = make_pbr_mat("IvoryFang", (0.95, 0.91, 0.80, 1.0), roughness=0.18, coat_weight=0.45)
    stone_mat = make_pbr_mat("StonePlinth", (0.07, 0.08, 0.11, 1.0), metallic=0.18, roughness=0.52, noise_scale=12.0, noise_strength=0.16)
    ring_glow = make_pbr_mat("PlinthGlowRing", (1.0, 0.55, 0.12, 1.0), emission=(1.0, 0.46, 0.08, 1.0), emission_strength=3.2)

    # Sculpted circular plinth base
    add_cyl("PedestalBase", (0.0, 0.55, -1.78), 2.35, 0.24, stone_mat, verts=64)
    add_cyl("PedestalTop", (0.0, 0.55, -1.60), 1.98, 0.12, stone_mat, verts=64)
    add_torus("PedestalRing", (0.0, 0.55, -1.56), 1.99, 0.025, ring_glow)

    # Seamless lofted S-curve neck -> skull -> tapered armored snout!
    neck_skull_rings = [
        ellipse_ring((0.0, 1.48, -1.48), 0.78, 0.72, segs=28, pitch=-0.22, bottom_flat=0.15),
        ellipse_ring((0.0, 1.24, -0.82), 0.66, 0.64, segs=28, pitch=-0.16, bottom_flat=0.12),
        ellipse_ring((0.0, 0.88, -0.10), 0.62, 0.58, segs=28, pitch=-0.08),
        ellipse_ring((0.0, 0.48, 0.48), 0.74, 0.66, segs=28, pitch=0.12, top_pinch=0.18),
        ellipse_ring((0.0, 0.05, 0.66), 0.82, 0.68, segs=28, pitch=0.16, top_pinch=0.22, bottom_flat=0.24),
        ellipse_ring((0.0, -0.52, 0.58), 0.66, 0.50, segs=28, pitch=0.10, top_pinch=0.26, bottom_flat=0.35),
        ellipse_ring((0.0, -1.16, 0.50), 0.52, 0.36, segs=28, pitch=0.04, top_pinch=0.28, bottom_flat=0.40),
        ellipse_ring((0.0, -1.72, 0.48), 0.40, 0.28, segs=28, pitch=0.00, top_pinch=0.22, bottom_flat=0.42),
        ellipse_ring((0.0, -2.02, 0.52), 0.26, 0.18, segs=28, pitch=-0.05, bottom_flat=0.35),
    ]
    add_loft("DragonHeadNeck", neck_skull_rings, scales, cap_ends=True, subsurf=1)

    # Seamless lofted articulated lower jaw (snugly nestled beneath snout with menacing open bite)
    jaw_rings = [
        ellipse_ring((0.0, 0.18, 0.05), 0.52, 0.28, segs=24, pitch=0.26, top_pinch=0.30),
        ellipse_ring((0.0, -0.46, 0.02), 0.46, 0.22, segs=24, pitch=0.22),
        ellipse_ring((0.0, -1.12, -0.02), 0.36, 0.18, segs=24, pitch=0.18),
        ellipse_ring((0.0, -1.66, 0.00), 0.25, 0.13, segs=24, pitch=0.10),
        ellipse_ring((0.0, -1.90, 0.04), 0.13, 0.08, segs=24, pitch=0.00),
    ]
    add_loft("DragonLowerJaw", jaw_rings, scales, cap_ends=True, subsurf=1)
    add_sphere("InnerMouth", (0.0, -0.82, 0.22), (0.34, 0.62, 0.16), mouth_dark, subsurf=1)

    # Overlapping armored gold throat & neck chevron belly plates
    for i in range(6):
        t = i / 5.0
        y = 1.24 - t * 1.48
        z = -1.24 + t * 1.22
        sc = 0.64 - 0.18 * t
        add_sphere(f"BellyPlate_{i}", (0.0, y - 0.48, z), (sc, 0.24, 0.13), armor_gold, subsurf=1, rot=(0.48 - t * 0.22, 0.0, 0.0))

    # Fierce snout bridge ridge + raised sculpted nostril flares
    for i, (y, z, h, w) in enumerate([(-0.48, 0.94, 0.12, 0.14), (-1.05, 0.78, 0.10, 0.11), (-1.52, 0.68, 0.09, 0.09)]):
        add_sphere(f"SnoutRidge_{i}", (0.0, y, z), (w, 0.28, h), armor_gold, subsurf=1, rot=(-0.18, 0.0, 0.0))

    # Symmetrical sculpted brow armor, recessed glowing amber eyes with black slit pupils, swept ridged horns, cheek blades, fangs
    for s in (-1, 1):
        add_curved_horn(
            f"BrowCrest_{s}",
            [(s * 0.26, -0.92, 0.74), (s * 0.56, -0.46, 0.98), (s * 0.74, 0.06, 1.06), (s * 0.76, 0.44, 0.96)],
            [0.09, 0.15, 0.16, 0.09],
            scales, segs=16, ridge_amp=0.05, ridge_freq=2.0,
        )
        # Eye globe + razor vertical slit pupil
        add_sphere(f"EyeIris_{s}", (s * 0.58, -0.44, 0.72), (0.14, 0.14, 0.13), eye_iris, subsurf=0)
        add_sphere(f"EyePupil_{s}", (s * 0.635, -0.545, 0.72), (0.025, 0.05, 0.105), eye_pupil, subsurf=0, rot=(0.0, 0.0, s * -0.52))
        add_sphere(f"NostrilFlare_{s}", (s * 0.24, -1.78, 0.60), (0.12, 0.17, 0.08), scales, subsurf=1, rot=(0.15, s * 0.22, s * -0.22))
        add_sphere(f"NostrilHole_{s}", (s * 0.23, -1.91, 0.58), (0.06, 0.06, 0.04), eye_pupil, subsurf=0)

        # Sweeping majestic ridged obsidian primary horns (one continuous organic curve!)
        add_curved_horn(
            f"MainHorn_{s}",
            [
                (s * 0.44, 0.26, 1.12),
                (s * 0.68, 0.74, 1.56),
                (s * 0.88, 1.38, 1.76),
                (s * 0.96, 1.98, 2.08),
            ],
            [0.19, 0.14, 0.085, 0.016],
            horn_mat, segs=20, ridge_amp=0.10, ridge_freq=2.4,
        )
        # Secondary lower temple horns
        add_curved_horn(
            f"TempleHorn_{s}",
            [
                (s * 0.66, 0.28, 0.52),
                (s * 0.96, 0.68, 0.62),
                (s * 1.14, 1.12, 0.80),
            ],
            [0.13, 0.075, 0.014],
            armor_gold, segs=16, ridge_amp=0.07, ridge_freq=2.5,
        )
        # Jawline guard spike
        add_curved_horn(
            f"JawSpike_{s}",
            [(s * 0.50, 0.12, 0.14), (s * 0.78, 0.48, 0.06), (s * 0.96, 0.86, 0.12)],
            [0.10, 0.055, 0.012],
            horn_mat, segs=14, ridge_amp=0.06, ridge_freq=2.2,
        )
        # Curved razor-sharp upper and lower fangs
        add_cone(f"UpperFangMain_{s}", (s * 0.30, -1.58, 0.20), 0.068, 0.008, 0.36, fang_mat, rot=(math.pi + 0.14, 0.0, 0.0), verts=16)
        add_cone(f"UpperFangMid_{s}", (s * 0.41, -1.16, 0.24), 0.048, 0.008, 0.24, fang_mat, rot=(math.pi + 0.10, 0.0, 0.0), verts=14)
        add_cone(f"UpperFangRear_{s}", (s * 0.46, -0.82, 0.26), 0.038, 0.008, 0.18, fang_mat, rot=(math.pi + 0.08, 0.0, 0.0), verts=12)
        add_cone(f"LowerFangMain_{s}", (s * 0.23, -1.50, 0.14), 0.052, 0.008, 0.26, fang_mat, rot=(-0.18, 0.0, 0.0), verts=14)
        add_cone(f"LowerFangMid_{s}", (s * 0.34, -1.04, 0.12), 0.040, 0.008, 0.19, fang_mat, rot=(-0.14, 0.0, 0.0), verts=12)

    # Dorsal jagged golden crest fin spines running gracefully down crown & neck
    crest_pts = [
        (0.0, 0.12, 1.38, 0.52), (0.0, 0.52, 1.24, 0.62), (0.0, 0.90, 0.88, 0.60),
        (0.0, 1.28, 0.32, 0.56), (0.0, 1.62, -0.30, 0.50), (0.0, 1.88, -0.92, 0.46),
    ]
    for i, (_, y, z, h) in enumerate(crest_pts):
        add_curved_horn(
            f"Crest_{i}",
            [(0.0, y - 0.14, z - 0.18), (0.0, y + 0.04, z + h * 0.45), (0.0, y + 0.36, z + h * 0.82)],
            [0.10, 0.055, 0.012],
            armor_gold, segs=12, ridge_amp=0.03, ridge_freq=1.8,
        )

    # Generous heroic 3/4 framing showing full swept horns, snout, fangs & glowing plinth!
    setup_studio((5.6, -7.8, 2.35), (0.0, 0.08, 0.32), world_rgba=(0.012, 0.009, 0.018, 1.0), key_energy=940.0, rim_color=(1.0, 0.52, 0.18), lens=42.0)


def build_knight_rig():
    bpy.ops.wm.read_factory_settings(use_empty=True)
    steel = make_pbr_mat(
        "KnightSteel", (0.28, 0.35, 0.46, 1.0), color_variation=(0.14, 0.18, 0.25, 1.0),
        metallic=0.92, roughness=0.25, coat_weight=0.22,
        noise_scale=28.0, noise_strength=0.10,
    )
    gold = make_pbr_mat(
        "ArmorTrim", (0.90, 0.71, 0.32, 1.0),
        metallic=0.95, roughness=0.20, coat_weight=0.30,
        noise_scale=32.0, noise_strength=0.06,
    )
    under = make_pbr_mat("UnderSuit", (0.09, 0.10, 0.13, 1.0), metallic=0.28, roughness=0.58, noise_scale=42.0, noise_strength=0.16)
    cape_mat = make_pbr_mat("RoyalCape", (0.48, 0.05, 0.07, 1.0), metallic=0.08, roughness=0.68, noise_scale=22.0, noise_strength=0.12)
    visor = make_pbr_mat("VisorGlow", (0.18, 0.86, 1.0, 1.0), emission=(0.14, 0.78, 1.0, 1.0), emission_strength=4.5)
    blade_mat = make_pbr_mat("SwordBlade", (0.86, 0.90, 0.96, 1.0), metallic=0.98, roughness=0.12, coat_weight=0.3)
    stone_mat = make_pbr_mat("StonePlinth", (0.08, 0.10, 0.14, 1.0), metallic=0.18, roughness=0.52, noise_scale=12.0, noise_strength=0.14)
    ring_glow = make_pbr_mat("PlinthGlowRing", (0.20, 0.78, 1.0, 1.0), emission=(0.14, 0.70, 1.0, 1.0), emission_strength=2.8)

    add_cyl("StageBase", (0.0, 0.0, -0.14), 2.25, 0.22, stone_mat, verts=64)
    add_cyl("StageTop", (0.0, 0.0, -0.02), 1.92, 0.06, stone_mat, verts=64)
    add_torus("StageRing", (0.0, 0.0, 0.01), 1.93, 0.022, ring_glow)

    # Real 11-bone Armature skeleton
    bpy.ops.object.armature_add(location=(0.0, 0.0, 0.0))
    rig = bpy.context.active_object
    rig.name = "KnightRig"
    bpy.ops.object.mode_set(mode="EDIT")
    eb = rig.data.edit_bones
    eb.remove(eb[0])

    def add_bone(name, head, tail, parent=None):
        b = eb.new(name)
        b.head = head
        b.tail = tail
        if parent is not None:
            b.parent = parent
        return b

    root = add_bone("Root", (0, 0, 0.96), (0, 0, 1.22))
    spine = add_bone("Spine", (0, 0, 1.22), (0, 0, 2.04), root)
    head = add_bone("Head", (0, 0, 2.06), (0, 0, 2.66), spine)
    for side, s in (("L", 1.0), ("R", -1.0)):
        ua = add_bone(f"UpperArm.{side}", (s * 0.56, 0, 1.92), (s * 0.64, 0, 1.44), spine)
        add_bone(f"Forearm.{side}", (s * 0.64, 0, 1.44), (s * 0.68, 0, 0.96), ua)
        th = add_bone(f"Thigh.{side}", (s * 0.22, 0, 0.96), (s * 0.23, 0, 0.52), root)
        add_bone(f"Shin.{side}", (s * 0.23, 0, 0.52), (s * 0.23, 0, 0.06), th)
    bpy.ops.object.mode_set(mode="OBJECT")

    # Sculpted volumetric V-tapered armored torso cuirass + waist tassets + glowing core
    cuirass_rings = [
        horiz_ring((0, 0, 1.16), 0.30, 0.21, segs=24, front_pinch=0.08),
        horiz_ring((0, 0, 1.44), 0.38, 0.26, segs=24, front_pinch=0.14),
        horiz_ring((0, 0, 1.72), 0.45, 0.30, segs=24, front_pinch=0.18),
        horiz_ring((0, 0, 1.94), 0.42, 0.26, segs=24, front_pinch=0.10),
        horiz_ring((0, 0, 2.04), 0.22, 0.17, segs=24),
    ]
    cuirass = add_loft("ChestCuirass", cuirass_rings, steel, cap_ends=True, subsurf=1)
    chest_trim = add_box("ChestCrest", (0, -0.32, 1.68), (0.14, 0.045, 0.22), gold, bevel=0.02)
    chest_core = add_sphere("ChestCore", (0, -0.365, 1.70), (0.065, 0.028, 0.065), visor, subsurf=0)
    belt = add_box("Belt", (0, 0, 1.12), (0.34, 0.24, 0.065), gold, bevel=0.02)
    pelvis = add_box("Pelvis", (0, 0, 0.98), (0.31, 0.21, 0.12), under, bevel=0.03)
    fauld = add_loft(
        "WaistTassets",
        [
            horiz_ring((0, 0, 1.12), 0.34, 0.24, segs=24, front_pinch=0.08),
            horiz_ring((0, 0, 0.86), 0.41, 0.28, segs=24, front_pinch=0.10),
        ],
        steel, cap_ends=False, subsurf=1,
    )
    neck = add_cyl("Neck", (0, 0, 2.07), 0.135, 0.18, under)

    # Flowing armored cape sweeping cleanly behind shoulders
    cape_rings = [
        [(-0.40, 0.26, 1.94), (-0.18, 0.29, 1.96), (0.18, 0.29, 1.96), (0.40, 0.26, 1.94)],
        [(-0.48, 0.39, 1.42), (-0.18, 0.43, 1.42), (0.18, 0.43, 1.42), (0.48, 0.39, 1.42)],
        [(-0.56, 0.52, 0.86), (-0.20, 0.56, 0.84), (0.20, 0.56, 0.84), (0.56, 0.52, 0.86)],
        [(-0.66, 0.66, 0.32), (-0.22, 0.70, 0.28), (0.22, 0.70, 0.28), (0.66, 0.66, 0.32)],
    ]
    cape = add_loft("KnightCape", cape_rings, cape_mat, cap_ends=False, subsurf=1)

    # Sculpted volumetric Great Helm + flush T-slit glowing visor + swept gold crest plume
    helmet = add_loft(
        "Helmet",
        [
            horiz_ring((0, -0.01, 2.10), 0.19, 0.21, segs=24, front_pinch=0.14),
            horiz_ring((0, -0.01, 2.34), 0.23, 0.25, segs=24, front_pinch=0.18),
            horiz_ring((0, 0.00, 2.54), 0.21, 0.23, segs=24, front_pinch=0.14),
            horiz_ring((0, 0.01, 2.66), 0.12, 0.14, segs=24),
        ],
        steel, cap_ends=True, subsurf=1,
    )
    visor_h = add_box("VisorH", (0, -0.27, 2.38), (0.145, 0.04, 0.025), visor, bevel=0.006)
    visor_v = add_box("VisorV", (0, -0.28, 2.28), (0.024, 0.035, 0.105), visor, bevel=0.006)
    helmet_band = add_box("HelmTrim", (0, -0.25, 2.425), (0.175, 0.045, 0.022), gold, bevel=0.006)
    plume = add_curved_horn(
        "HelmetPlume",
        [(0.0, -0.08, 2.62), (0.0, 0.08, 2.86), (0.0, 0.34, 2.80), (0.0, 0.45, 2.50)],
        [0.042, 0.072, 0.056, 0.020],
        gold, segs=12, ridge_amp=0.02, ridge_freq=1.5,
    )

    parts = [
        (cuirass, "Spine"), (chest_trim, "Spine"), (chest_core, "Spine"),
        (cape, "Spine"), (neck, "Spine"), (belt, "Root"), (pelvis, "Root"), (fauld, "Root"),
        (helmet, "Head"), (visor_h, "Head"), (visor_v, "Head"), (helmet_band, "Head"), (plume, "Head"),
    ]

    for side, s in (("L", 1.0), ("R", -1.0)):
        # Multi-tier sculpted pauldrons
        p_top = add_sphere(f"PauldronTop_{side}", (s * 0.56, 0, 1.94), (0.23, 0.24, 0.16), steel, subsurf=1, rot=(0, s * 0.28, 0))
        p_trim = add_sphere(f"PauldronGold_{side}", (s * 0.62, 0, 1.84), (0.21, 0.22, 0.08), gold, subsurf=1, rot=(0, s * 0.38, 0))
        ua_mesh = add_cyl(f"UpperArm_{side}", (s * 0.60, 0, 1.66), 0.115, 0.44, under)
        elbow = add_sphere(f"Elbow_{side}", (s * 0.64, 0, 1.44), (0.105, 0.11, 0.09), gold, subsurf=0)
        fa_mesh = add_cyl(f"Forearm_{side}", (s * 0.66, 0, 1.20), 0.105, 0.44, steel)
        gaunt = add_sphere(f"Gauntlet_{side}", (s * 0.68, -0.02, 0.96), (0.09, 0.10, 0.10), gold, subsurf=0)

        thigh = add_cyl(f"Thigh_{side}", (s * 0.22, 0, 0.74), 0.14, 0.46, steel)
        knee = add_sphere(f"KneePad_{side}", (s * 0.23, -0.14, 0.52), (0.105, 0.075, 0.11), gold, subsurf=0)
        shin = add_cyl(f"Shin_{side}", (s * 0.23, 0, 0.29), 0.12, 0.46, steel)
        boot = add_box(f"Boot_{side}", (s * 0.23, -0.09, 0.075), (0.125, 0.22, 0.075), gold, bevel=0.025)

        parts.extend([
            (p_top, f"UpperArm.{side}"), (p_trim, f"UpperArm.{side}"), (ua_mesh, f"UpperArm.{side}"),
            (elbow, f"Forearm.{side}"), (fa_mesh, f"Forearm.{side}"), (gaunt, f"Forearm.{side}"),
            (thigh, f"Thigh.{side}"), (knee, f"Shin.{side}"), (shin, f"Shin.{side}"), (boot, f"Shin.{side}"),
        ])

    # Hero connected beveled broadsword held seamlessly in right gauntlet (shared centerline vector!)
    sw_anchor = mathutils.Vector((-0.68, -0.02, 0.96))
    sw_dir = mathutils.Vector((0.0, -0.96, 0.28)).normalized()  # angled proudly forward & slightly up!
    sw_rot = sw_dir.to_track_quat("-Y", "Z").to_euler()
    sw_cyl_rot = sw_dir.to_track_quat("Z", "Y").to_euler()
    sw_pommel = add_sphere("SwordPommel", tuple(sw_anchor - sw_dir * 0.17), (0.048, 0.048, 0.048), gold, subsurf=0)
    sw_hilt = add_cyl("SwordHilt", tuple(sw_anchor), 0.026, 0.30, under, rot=sw_cyl_rot)
    sw_guard = add_box("SwordGuard", tuple(sw_anchor + sw_dir * 0.16), (0.19, 0.030, 0.032), gold, bevel=0.010, rot=sw_rot)
    sw_blade = add_box("SwordBlade", tuple(sw_anchor + sw_dir * 0.72), (0.052, 0.56, 0.015), blade_mat, bevel=0.008, rot=sw_rot)
    sw_tip = add_cone("SwordTip", tuple(sw_anchor + sw_dir * 1.40), 0.052, 0.005, 0.28, blade_mat, rot=sw_cyl_rot, verts=4)
    for sw in (sw_hilt, sw_pommel, sw_guard, sw_blade, sw_tip):
        parts.append((sw, "Forearm.R"))

    for obj, bone_name in parts:
        world_mat = obj.matrix_world.copy()
        obj.parent = rig
        obj.parent_type = "BONE"
        obj.parent_bone = bone_name
        bpy.context.view_layer.update()
        obj.matrix_world = world_mat

    # Smooth 32-frame Walk Cycle loop on pose bones!
    scene = bpy.context.scene
    scene.frame_start = 1
    scene.frame_end = 32
    scene.render.fps = 24
    bpy.context.view_layer.objects.active = rig
    bpy.ops.object.mode_set(mode="POSE")
    pose_map = [
        (1, 0.36, -0.36, -0.30, 0.24, 0.10, 0.24),
        (9, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0),
        (17, -0.36, 0.36, 0.30, -0.24, 0.24, 0.10),
        (25, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0),
        (32, 0.36, -0.36, -0.30, 0.24, 0.10, 0.24),
    ]
    for frame, tl, tr, al, ar, kl, kr in pose_map:
        scene.frame_set(frame)
        for name, ang in [
            ("Thigh.L", tl), ("Thigh.R", tr),
            ("UpperArm.L", al), ("UpperArm.R", ar),
            ("Shin.L", kl), ("Shin.R", kr),
        ]:
            pb = rig.pose.bones[name]
            pb.rotation_mode = "XYZ"
            pb.rotation_euler = (ang, 0.0, 0.0)
            pb.keyframe_insert(data_path="rotation_euler", frame=frame)
    bpy.ops.object.mode_set(mode="OBJECT")
    scene.frame_set(1)

    # Full-body heroic framing with plenty of headroom and boots + plinth cleanly inside frame!
    setup_studio((4.8, -7.8, 2.30), (0.0, -0.10, 1.38), world_rgba=(0.010, 0.015, 0.028, 1.0), key_energy=880.0, rim_color=(0.35, 0.78, 1.0), lens=40.0)


def apply_non_destructive_edit(blend_path, prompt):
    bpy.ops.wm.open_mainfile(filepath=blend_path)
    p = prompt.lower()
    tint = None
    color_var = None
    if "emerald" in p or "green" in p or "పచ్చ" in p:
        tint = (0.05, 0.50, 0.26, 1.0)
        color_var = (0.015, 0.16, 0.09, 1.0)
    elif "gold" in p or "golden" in p or "బంగారు" in p:
        tint = (0.94, 0.74, 0.30, 1.0)
        color_var = (0.48, 0.32, 0.10, 1.0)
    elif "blue" in p or "sapphire" in p or "నీలం" in p:
        tint = (0.06, 0.34, 0.88, 1.0)
        color_var = (0.02, 0.10, 0.35, 1.0)
    elif "crimson" in p or "red" in p or "ఎరుపు" in p:
        tint = (0.62, 0.06, 0.08, 1.0)
        color_var = (0.20, 0.015, 0.02, 1.0)
    elif "silver" in p or "chrome" in p:
        tint = (0.82, 0.85, 0.90, 1.0)
        color_var = (0.42, 0.46, 0.52, 1.0)

    if tint is not None:
        skip_tokens = (
            "eye", "iris", "pupil", "mouth", "visor", "glow", "ring",
            "pedestal", "floor", "stage", "plinth", "fang", "ivory",
            "stone", "base", "horn", "blade",
        )
        for mat in bpy.data.materials:
            nl = mat.name.lower()
            if any(k in nl for k in skip_tokens) or ("gold" in nl and "emerald" in p):
                continue
            nt = mat.node_tree
            if nt is None:
                continue
            bsdf = nt.nodes.get("Principled BSDF")
            if bsdf:
                bsdf.inputs["Base Color"].default_value = tint
                for node in nt.nodes:
                    if node.type == "MIX" and getattr(node, "data_type", "") == "RGBA":
                        node.inputs["A"].default_value = color_var
                        node.inputs["B"].default_value = tint
                if "metallic" in p or "shiny" in p or "chrome" in p:
                    bsdf.inputs["Metallic"].default_value = 0.90
                    bsdf.inputs["Roughness"].default_value = 0.22

    if "scale up" in p or "bigger" in p or "larger" in p:
        for obj in bpy.context.scene.objects:
            if obj.type in ("MESH", "ARMATURE") and obj.parent is None and not any(k in obj.name.lower() for k in ("pedestal", "floor", "stage", "plinth")):
                obj.scale = tuple(c * 1.25 for c in obj.scale)

    if "rim" in p or "glow" in p or "cinematic" in p:
        bpy.ops.object.light_add(type="AREA", location=(0.0, 5.2, 4.4))
        rim = bpy.context.active_object
        rim.name = "AddedRimLight"
        rim.data.energy = 680.0
        rim.data.color = (0.35, 0.92, 0.72) if "emerald" in p else ((0.35, 0.78, 1.0) if "blue" in p else (1.0, 0.78, 0.35))
        rim.data.size = 6.0
        d = mathutils.Vector((0.0 - rim.location.x, 0.0 - rim.location.y, 0.5 - rim.location.z))
        rim.rotation_euler = d.to_track_quat("-Z", "Y").to_euler()

    ensure_eevee(bpy.context.scene)


def audit_scene():
    meshes = [o for o in bpy.context.scene.objects if o.type == "MESH"]
    armatures = [o for o in bpy.context.scene.objects if o.type == "ARMATURE"]
    verts = sum(len(o.data.vertices) for o in meshes)
    polys = sum(len(o.data.polygons) for o in meshes)
    bones = sum(len(a.data.bones) for a in armatures)
    no_mat = [o.name for o in meshes if not o.data.materials]
    return {
        "ok": len(meshes) > 0 and len(no_mat) == 0 and bpy.context.scene.camera is not None,
        "blenderVersion": bpy.app.version_string,
        "meshCount": len(meshes),
        "totalVertices": verts,
        "totalPolygons": polys,
        "materialCount": len(bpy.data.materials),
        "meshesWithoutMaterial": no_mat,
        "armatureCount": len(armatures),
        "boneCount": bones,
        "frameRange": [bpy.context.scene.frame_start, bpy.context.scene.frame_end],
    }


def main():
    cfg = parse_args()
    out_dir = cfg["out_dir"]
    os.makedirs(out_dir, exist_ok=True)
    w, h = [int(x) for x in cfg["res"].lower().split("x", 1)]

    if cfg["edit"]:
        apply_non_destructive_edit(cfg["edit"], cfg["prompt"])
        stem = os.path.splitext(os.path.basename(cfg["edit"]))[0] + "_edited"
    elif cfg["preset"] in ("knight_rig", "rig", "walk_cycle", "knight"):
        build_knight_rig()
        stem = "knight_rig"
    else:
        build_dragon()
        stem = "dragon"

    blend_out = os.path.join(out_dir, f"{stem}.blend")
    glb_out = os.path.join(out_dir, f"{stem}.glb")
    preview_out = os.path.join(out_dir, f"{stem}_preview.png")
    report_out = os.path.join(out_dir, f"{stem}_quality_report.json")

    bpy.context.scene.render.resolution_x = w
    bpy.context.scene.render.resolution_y = h
    bpy.context.scene.render.image_settings.file_format = "PNG"
    bpy.context.scene.render.filepath = preview_out

    bpy.ops.wm.save_as_mainfile(filepath=blend_out)
    bpy.ops.export_scene.gltf(filepath=glb_out, export_format="GLB")
    bpy.ops.render.render(write_still=True)

    report = audit_scene()
    report["blendPath"] = blend_out
    report["glbPath"] = glb_out
    report["previewPath"] = preview_out
    with open(report_out, "w", encoding="utf-8") as f:
        json.dump(report, f, indent=2)
    print("NEXPILOT_BLENDER_WORKFLOW_OK", json.dumps(report))


if __name__ == "__main__":
    main()
