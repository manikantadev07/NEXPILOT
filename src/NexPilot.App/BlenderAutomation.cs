using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using NexPilot.Core;

namespace NexPilot.App;

public sealed record BlenderRunResult(
    bool Ok,
    string Message,
    string? ScriptPath = null,
    string? OutputPath = null,
    string? GlbPath = null,
    string? ErrorLog = null);

/// <summary>
/// Skydive-grade safe Blender automation runner (V14).
/// - Supports instant offline parametric bpy templates (house, car, tree/forest, robot/human, city, rocket, game level, room, custom showcase).
/// - Saves real .py script + .blend file + Unity-ready .glb export under Documents\NexPilot\BlenderProjects\.
/// - Supports AI-generated custom bpy scripts strictly validated against SafetyGuard before execution.
/// - Imports latest downloaded .glb/.gltf/.fbx/.obj assets cleanly into Blender.
/// </summary>
public static class BlenderAutomation
{
    private static readonly string[] AssetExtensions = [".glb", ".gltf", ".fbx", ".obj", ".blend"];

    public static string ProjectsRoot => SafeFilePreservation.ResolveWritableOutputDir(
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "NexPilot", "BlenderProjects"),
        "BlenderProjects");

    public static string? FindBlenderExecutable()
    {
        var candidates = new List<string>();
        // 0. Bundled Blender extracted by NexPilot-Setup.exe (works offline on ANY Windows laptop!)
        foreach (var bundledRoot in new[]
                 {
                     Path.Combine(AppContext.BaseDirectory, "tools"),
                     Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "NexPilot", "tools"),
                     Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NexPilot", "tools")
                 })
        {
            if (string.IsNullOrWhiteSpace(bundledRoot) || !Directory.Exists(bundledRoot)) continue;
            try
            {
                foreach (var dir in Directory.GetDirectories(bundledRoot, "Blender*").OrderByDescending(d => d))
                {
                    var exe = Path.Combine(dir, "blender.exe");
                    if (File.Exists(exe)) candidates.Add(exe);
                }
            }
            catch { }
        }
        foreach (var pf in new[]
                 {
                     Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                     Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                     Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs"),
                     @"D:\Program Files",
                     @"E:\Program Files"
                 })
        {
            if (string.IsNullOrWhiteSpace(pf)) continue;
            var root = Path.Combine(pf, "Blender Foundation");
            if (!Directory.Exists(root)) continue;
            try
            {
                foreach (var dir in Directory.GetDirectories(root, "Blender*").OrderByDescending(d => d))
                {
                    var exe = Path.Combine(dir, "blender.exe");
                    if (File.Exists(exe)) candidates.Add(exe);
                }
            }
            catch { }
        }
        // Check Steam & Scoop installs common on other laptops
        foreach (var extra in new[]
                 {
                     Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), @"Steam\steamapps\common\Blender\blender.exe"),
                     @"D:\SteamLibrary\steamapps\common\Blender\blender.exe",
                     @"E:\SteamLibrary\steamapps\common\Blender\blender.exe",
                     Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), @"scoop\apps\blender\current\blender.exe")
                 })
        {
            try { if (File.Exists(extra)) candidates.Add(extra); } catch { }
        }
        var pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (var dir in pathEnv.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                var exe = Path.Combine(dir.Trim(), "blender.exe");
                if (File.Exists(exe)) candidates.Add(exe);
            }
            catch { }
        }
        return candidates.FirstOrDefault();
    }

    public static string? ExtractAndFinalizeBlenderScript(string? rawResponse, string blendPath, string glbPath, string? renderPreviewPath = null, bool configureLiveViewport = false)
    {
        if (string.IsNullOrWhiteSpace(rawResponse)) return null;
        var text = rawResponse.Trim();
        string script = text;

        // 1. JSON payload {"script":"..."}
        var jStart = text.IndexOf('{');
        var jEnd = text.LastIndexOf('}');
        if (jStart >= 0 && jEnd > jStart)
        {
            try
            {
                using var doc = System.Text.Json.JsonDocument.Parse(text[jStart..(jEnd + 1)]);
                if (doc.RootElement.TryGetProperty("script", out var sc) && sc.ValueKind == System.Text.Json.JsonValueKind.String)
                    script = sc.GetString() ?? "";
            }
            catch { }
        }

        // 2. Markdown ```python ... ``` fence
        var fence = Regex.Match(script, @"```(?:python|py)?\s*\r?\n([\s\S]*?)```", RegexOptions.IgnoreCase);
        if (fence.Success) script = fence.Groups[1].Value.Trim();

        var (safe, _) = SafetyGuard.ValidateBlenderScript(script);
        if (!safe) return null;

        var sb = new StringBuilder(script.TrimEnd());
        sb.AppendLine();
        if (!script.Contains("save_as_mainfile", StringComparison.Ordinal))
            sb.AppendLine($"bpy.ops.wm.save_as_mainfile(filepath=r\"{EscapePythonRaw(blendPath)}\")");
        if (!script.Contains("export_scene.gltf", StringComparison.Ordinal))
            sb.AppendLine($"bpy.ops.export_scene.gltf(filepath=r\"{EscapePythonRaw(glbPath)}\", export_format='GLB')");
        if (!string.IsNullOrWhiteSpace(renderPreviewPath) && !script.Contains("render.render", StringComparison.Ordinal))
        {
            sb.AppendLine("bpy.context.scene.render.resolution_x = 1280");
            sb.AppendLine("bpy.context.scene.render.resolution_y = 720");
            sb.AppendLine("bpy.context.scene.render.image_settings.file_format = 'PNG'");
            sb.AppendLine($"bpy.context.scene.render.filepath = r\"{EscapePythonRaw(renderPreviewPath)}\"");
            sb.AppendLine("bpy.ops.render.render(write_still=True)");
        }
        if (configureLiveViewport)
        {
            sb.AppendLine("try:");
            sb.AppendLine("    for _w in bpy.context.window_manager.windows:");
            sb.AppendLine("        for _a in _w.screen.areas:");
            sb.AppendLine("            if _a.type == 'VIEW_3D':");
            sb.AppendLine("                for _sp in _a.spaces:");
            sb.AppendLine("                    if _sp.type == 'VIEW_3D':");
            sb.AppendLine("                        _sp.shading.type = 'MATERIAL'");
            sb.AppendLine("                        _sp.shading.use_scene_lights = True");
            sb.AppendLine("                        if bpy.context.scene.camera is not None: _sp.region_3d.view_perspective = 'CAMERA'");
            sb.AppendLine("except Exception:");
            sb.AppendLine("    pass");
        }
        return sb.ToString();
    }

    public static string Slugify(string input, string fallback = "scene")
    {
        var clean = Regex.Replace((input ?? "").ToLowerInvariant(), @"[^a-z0-9]+", "-").Trim('-');
        if (string.IsNullOrEmpty(clean)) return fallback;
        return clean.Length > 36 ? clean[..36].Trim('-') : clean;
    }

    /// <summary>
    /// Generates a safe, Blender 3.x/4.x compatible bpy Python script using ONLY `bpy` and `math`.
    /// Never imports os, subprocess, urllib, socket, ctypes, etc.
    /// </summary>
    public static (string Script, string TemplateKind, string BlendPath, string GlbPath) BuildProceduralSceneScript(
        string prompt,
        string projectDir,
        bool exportGlb = true,
        string? renderPreviewPath = null)
    {
        var p = (prompt ?? "").ToLowerInvariant();
        var slug = Slugify(prompt ?? "", "NexPilot");
        var blendPath = Path.Combine(projectDir, $"{slug}.blend");
        var glbPath = Path.Combine(projectDir, $"{slug}.glb");

        var kind = DetectTemplateKind(prompt);

        var sb = new StringBuilder();
        sb.AppendLine("import bpy");
        sb.AppendLine("import bmesh");
        sb.AppendLine("import math");
        sb.AppendLine("import mathutils");
        sb.AppendLine();
        sb.AppendLine("# NexPilot Blender Studio Safe Procedural Scene Builder");
        sb.AppendLine("bpy.ops.wm.read_factory_settings(use_empty=True)");
        sb.AppendLine();
        sb.AppendLine("""
            def enable_nodes(datablock):
                if bpy.app.version < (5, 0, 0) and hasattr(datablock, "use_nodes") and not datablock.use_nodes:
                    datablock.use_nodes = True

            def make_mat(name, rgba, metallic=0.0, roughness=0.45, emission=None):
                mat = bpy.data.materials.new(name=name)
                enable_nodes(mat)
                bsdf = mat.node_tree.nodes.get("Principled BSDF")
                if bsdf:
                    bsdf.inputs["Base Color"].default_value = rgba
                    bsdf.inputs["Metallic"].default_value = metallic
                    bsdf.inputs["Roughness"].default_value = roughness
                    if emission is not None and "Emission Color" in bsdf.inputs:
                        bsdf.inputs["Emission Color"].default_value = emission
                        if "Emission Strength" in bsdf.inputs:
                            bsdf.inputs["Emission Strength"].default_value = 3.0
                return mat

            def make_pbr_mat(name, rgba, metallic=0.0, roughness=0.4, emission=None, emission_strength=2.6, coat_weight=0.0, noise_scale=0.0, noise_strength=0.14, scale_voronoi=0.0, voronoi_strength=0.28, color_variation=None):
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
                    bpy.ops.object.select_all(action='DESELECT')
                    obj.select_set(True)
                    bpy.context.view_layer.objects.active = obj
                    bpy.ops.object.shade_smooth()
                    if subsurf > 0:
                        mod = obj.modifiers.new(name="Subsurf", type='SUBSURF')
                        mod.levels = subsurf
                        mod.render_levels = subsurf
                except Exception:
                    pass

            def add_box(name, loc, scale, mat, bevel=0.0, rot=(0.0, 0.0, 0.0)):
                bpy.ops.mesh.primitive_cube_add(location=(0.0, 0.0, 0.0))
                obj = bpy.context.active_object
                obj.name = name
                obj.scale = scale
                bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
                obj.location = loc
                obj.rotation_euler = rot
                if bevel > 0.0:
                    mod = obj.modifiers.new(name="Bevel", type='BEVEL')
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

            def add_sphere(name, loc, radius, mat, segs=24, scale=None, subsurf=0, rot=(0.0, 0.0, 0.0)):
                bpy.ops.mesh.primitive_uv_sphere_add(segments=segs, ring_count=18, radius=radius, location=(0.0, 0.0, 0.0))
                obj = bpy.context.active_object
                obj.name = name
                if scale is not None:
                    obj.scale = scale
                    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
                obj.location = loc
                obj.rotation_euler = rot
                smooth_obj(obj, subsurf=subsurf)
                assign(obj, mat)
                return obj

            def add_torus(name, loc, major_r, minor_r, mat, rot=(0.0, 0.0, 0.0), maj_seg=48, min_seg=18):
                bpy.ops.mesh.primitive_torus_add(location=loc, rotation=rot, major_segments=maj_seg, minor_segments=min_seg, major_radius=major_r, minor_radius=minor_r)
                obj = bpy.context.active_object
                obj.name = name
                smooth_obj(obj)
                assign(obj, mat)
                return obj

            def add_cone(name, loc, r1, r2, depth, mat, rot=(0.0, 0.0, 0.0), verts=24):
                bpy.ops.mesh.primitive_cone_add(vertices=verts, radius1=r1, radius2=r2, depth=depth, location=loc, rotation=rot)
                obj = bpy.context.active_object
                obj.name = name
                smooth_obj(obj)
                assign(obj, mat)
                return obj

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
                obj = bpy.data.objects.new(name, mesh)
                bpy.context.scene.collection.objects.link(obj)
                smooth_obj(obj, subsurf=subsurf)
                assign(obj, mat)
                return obj

            def ellipse_ring(center, rx, rz, segs=24, pitch=0.0, top_pinch=0.0, bottom_flat=0.0):
                cx, cy, cz = center
                cp, sp = math.cos(pitch), math.sin(pitch)
                pts = []
                for i in range(segs):
                    a = (2.0 * math.pi * i) / segs
                    ca, sa = math.cos(a), math.sin(a)
                    x = rx * ca
                    z = rz * sa
                    if sa > 0.0 and top_pinch > 0.0:
                        x *= (1.0 - top_pinch * sa)
                    if sa < 0.0 and bottom_flat > 0.0:
                        z *= (1.0 - bottom_flat * (-sa))
                    pts.append((cx + x, cy - z * sp, cz + z * cp))
                return pts

            def horiz_ring(center, rx, ry, segs=24, front_pinch=0.0):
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

            def add_curved_horn(name, ctrl_pts, radii, mat, segs=18, ridge_amp=0.09, ridge_freq=2.4):
                samples = []
                steps_per_seg = 6
                total = (len(ctrl_pts) - 1) * steps_per_seg
                pts_v = [mathutils.Vector(p) for p in ctrl_pts]
                for s in range(total + 1):
                    t = s / total
                    pos_f = t * (len(pts_v) - 1)
                    idx = min(int(pos_f), len(pts_v) - 2)
                    u = pos_f - idx
                    p0, p1 = pts_v[max(0, idx - 1)], pts_v[idx]
                    p2, p3 = pts_v[idx + 1], pts_v[min(len(pts_v) - 1, idx + 2)]
                    u2, u3 = u * u, u * u * u
                    pos = 0.5 * ((2.0 * p1) + (-p0 + p2) * u + (2.0 * p0 - 5.0 * p1 + 4.0 * p2 - p3) * u2 + (-p0 + 3.0 * p1 - 3.0 * p2 + p3) * u3)
                    r = (radii[idx] * (1.0 - u) + radii[idx + 1] * u) * (1.0 + ridge_amp * math.sin(s * ridge_freq) * (1.0 - t * 0.7))
                    samples.append((pos, max(0.008, r)))
                rings = []
                for i, (pos, r) in enumerate(samples):
                    tangent = (samples[1][0] - pos).normalized() if i == 0 else ((pos - samples[-2][0]).normalized() if i == len(samples) - 1 else (samples[i + 1][0] - samples[i - 1][0]).normalized())
                    up = mathutils.Vector((0.0, 0.0, 1.0))
                    if abs(tangent.dot(up)) > 0.92:
                        up = mathutils.Vector((1.0, 0.0, 0.0))
                    side = tangent.cross(up).normalized()
                    norm = side.cross(tangent).normalized()
                    rings.append([tuple(pos + (side * math.cos(2.0 * math.pi * j / segs) + norm * math.sin(2.0 * math.pi * j / segs)) * r) for j in range(segs)])
                return add_loft(name, rings, mat, cap_ends=True, subsurf=1)

            def setup_studio(cam_loc=(8.0, -9.0, 6.0), target=(0.0, 0.0, 1.0), world_rgba=(0.012, 0.016, 0.030, 1.0), key_energy=760.0, rim_color=(0.45, 0.72, 1.0), lens=48.0):
                scene = bpy.context.scene
                for eng in ('BLENDER_EEVEE', 'BLENDER_EEVEE_NEXT'):
                    try:
                        scene.render.engine = eng
                        break
                    except Exception:
                        pass
                try:
                    scene.view_settings.view_transform = "AgX"
                except Exception:
                    pass
                if scene.world is None:
                    scene.world = bpy.data.worlds.new("StudioWorld")
                enable_nodes(scene.world)
                bg = scene.world.node_tree.nodes.get("Background")
                if bg:
                    bg.inputs[0].default_value = world_rgba
                    bg.inputs[1].default_value = 0.78
                def aim(obj, tgt):
                    d = mathutils.Vector((tgt[0] - obj.location.x, tgt[1] - obj.location.y, tgt[2] - obj.location.z))
                    obj.rotation_euler = d.to_track_quat('-Z', 'Y').to_euler()
                bpy.ops.object.light_add(type='AREA', location=(-4.6, -6.2, 4.8))
                key = bpy.context.active_object
                key.data.energy = key_energy
                key.data.color = (1.0, 0.90, 0.76)
                key.data.size = 4.6
                aim(key, target)
                bpy.ops.object.light_add(type='AREA', location=(5.2, -4.4, 2.8))
                fill = bpy.context.active_object
                fill.data.energy = key_energy * 0.42
                fill.data.color = (0.72, 0.85, 1.0)
                fill.data.size = 4.2
                aim(fill, target)
                bpy.ops.object.light_add(type='AREA', location=(0.8, 5.2, 4.6))
                rim = bpy.context.active_object
                rim.data.energy = key_energy * 0.82
                rim.data.color = rim_color
                rim.data.size = 5.5
                aim(rim, target)
                bpy.ops.object.camera_add(location=cam_loc)
                cam = bpy.context.active_object
                cam.data.lens = lens
                aim(cam, target)
                scene.camera = cam
            """);
        sb.AppendLine();

        switch (kind)
        {
            case "cinematic_title":
                var displayTitle = ExtractCinematicTitle(prompt ?? "");
                sb.AppendLine($"TITLE_TEXT = \"{EscapePythonRaw(displayTitle)}\"");
                sb.AppendLine("""
                    scene = bpy.context.scene
                    scene.frame_start = 1
                    scene.frame_end = 144
                    scene.render.fps = 24
                    for eng in ('BLENDER_EEVEE', 'BLENDER_EEVEE_NEXT'):
                        try:
                            scene.render.engine = eng
                            break
                        except Exception:
                            pass

                    # Deep midnight-navy cinematic studio world (#020713)
                    if scene.world is None:
                        scene.world = bpy.data.worlds.new("EpicWorld")
                    enable_nodes(scene.world)
                    bg = scene.world.node_tree.nodes.get("Background")
                    if bg:
                        bg.inputs[0].default_value = (0.002, 0.006, 0.022, 1.0)
                        bg.inputs[1].default_value = 0.7

                    gold_face = make_mat("ChampagneGold", (0.94, 0.78, 0.48, 1.0), metallic=0.92, roughness=0.22)
                    gold_shaft = make_mat("ArrowGold", (0.96, 0.80, 0.44, 1.0), metallic=0.88, roughness=0.30)
                    gold_edge = make_mat("AntiqueBronze", (0.76, 0.54, 0.24, 1.0), metallic=0.92, roughness=0.28)
                    gold_glow = make_mat("ArrowTipGlow", (1.0, 0.84, 0.44, 1.0), metallic=0.80, roughness=0.18, emission=(1.0, 0.74, 0.25, 1.0))

                    # Bold double-beveled 3D extruded Title Text
                    bpy.ops.object.text_add(location=(0.0, 0.0, 0.30), rotation=(math.pi / 2.0, 0.0, 0.0))
                    txt_obj = bpy.context.active_object
                    txt_obj.name = "HeroTitle"
                    txt_obj.data.body = TITLE_TEXT
                    txt_obj.data.align_x = 'CENTER'
                    txt_obj.data.align_y = 'CENTER'
                    txt_obj.data.size = 1.65 if len(TITLE_TEXT) <= 10 else 1.25
                    txt_obj.data.space_character = 1.08
                    txt_obj.data.extrude = 0.20
                    txt_obj.data.bevel_depth = 0.032
                    txt_obj.data.bevel_resolution = 4
                    assign(txt_obj, gold_face)

                    # Measure width so underline & sacred arrow match text proportionally
                    bpy.context.view_layer.update()
                    title_w = max(6.4, txt_obj.dimensions.x * 1.06)

                    # Symmetrical beveled gold rule / underline bar
                    add_box("GoldUnderline", (0.0, 0.0, -0.68), (title_w * 0.49, 0.065, 0.038), gold_edge, bevel=0.012)

                    # Ornate 3D Sacred Golden Arrow (animated slide-in beneath title!)
                    arrow_root = bpy.data.objects.new("SacredArrow", None)
                    scene.collection.objects.link(arrow_root)
                    arrow_root.location = (-title_w * 1.45, -0.05, -1.24)
                    arrow_len = title_w * 0.68

                    shaft = add_cyl("ArrowShaft", (0.0, 0.0, 0.0), 0.044, arrow_len, gold_shaft, rot=(0.0, math.pi / 2.0, 0.0), verts=24)
                    shaft.parent = arrow_root

                    head = add_cone("ArrowHead", (arrow_len * 0.5 + 0.40, 0.0, 0.0), 0.22, 0.01, 0.88, gold_glow, verts=4)
                    head.rotation_euler = (0.0, math.pi / 2.0, 0.0)
                    head.scale = (1.0, 0.40, 1.0)
                    head.parent = arrow_root

                    collar = add_cyl("ArrowCollar", (arrow_len * 0.48, 0.0, 0.0), 0.088, 0.14, gold_edge, rot=(0.0, math.pi / 2.0, 0.0), verts=16)
                    collar.parent = arrow_root

                    tail_ring = add_cyl("ArrowTailRing", (-arrow_len * 0.48, 0.0, 0.0), 0.072, 0.12, gold_edge, rot=(0.0, math.pi / 2.0, 0.0), verts=16)
                    tail_ring.parent = arrow_root

                    # Sleek twin feather fletching vanes attached cleanly right onto the tail shaft!
                    for side in (-1, 1):
                        fletch = add_box(f"ArrowFletch_{side}", (-arrow_len * 0.40, 0.0, side * 0.135), (0.48, 0.016, 0.085), gold_edge, bevel=0.006)
                        fletch.rotation_euler = (0.0, side * 0.26, 0.0)
                        fletch.parent = arrow_root

                    # Animate arrow flying smoothly into center beneath the title (frames 1 -> 55)
                    arrow_root.keyframe_insert(data_path="location", frame=1)
                    arrow_root.location = (0.0, -0.05, -1.24)
                    arrow_root.keyframe_insert(data_path="location", frame=55)
                    arrow_root.location = (0.08, -0.05, -1.24)
                    arrow_root.keyframe_insert(data_path="location", frame=144)

                    # Subtle tiny gold dust motes
                    ember_mat = make_mat("GoldDust", (1.0, 0.72, 0.28, 1.0), emission=(1.0, 0.68, 0.20, 1.0))
                    ember_positions = [(-4.2, 0.8, 1.35), (-2.6, 1.0, 1.65), (2.9, 0.9, 1.52), (4.6, 0.7, 0.95), (-4.7, 0.6, -1.65), (3.9, 0.8, -1.78), (0.6, 1.0, 1.80), (-0.9, 1.1, -1.88)]
                    for idx, ep in enumerate(ember_positions):
                        add_sphere(f"GoldEmber_{idx}", ep, 0.022, ember_mat, segs=10)

                    # Cinematic 3-point + arrow reflector + cool rim studio lighting
                    bpy.ops.object.light_add(type='AREA', location=(-4.6, -8.8, 3.8), rotation=(1.22, 0.0, -0.45))
                    key = bpy.context.active_object
                    key.data.energy = 820.0
                    key.data.color = (1.0, 0.88, 0.68)
                    key.data.size = 6.5

                    bpy.ops.object.light_add(type='AREA', location=(5.6, -7.2, 2.2), rotation=(1.35, 0.0, 0.58))
                    fill = bpy.context.active_object
                    fill.data.energy = 420.0
                    fill.data.color = (0.98, 0.82, 0.58)
                    fill.data.size = 5.5

                    bpy.ops.object.light_add(type='AREA', location=(0.0, -7.6, -1.35), rotation=(1.55, 0.0, 0.0))
                    arrow_light = bpy.context.active_object
                    arrow_light.data.energy = 520.0
                    arrow_light.data.color = (1.0, 0.86, 0.56)
                    arrow_light.data.size = 8.0

                    bpy.ops.object.light_add(type='AREA', location=(0.0, 4.4, 4.0), rotation=(-1.18, 0.0, 0.0))
                    rim = bpy.context.active_object
                    rim.data.energy = 320.0
                    rim.data.color = (0.45, 0.72, 1.0)
                    rim.data.size = 8.0

                    # Wide royal cinema framing with generous dark margins around title & arrow
                    import mathutils
                    cam_dist = max(16.2, title_w * 1.92)
                    bpy.ops.object.camera_add(location=(0.0, -cam_dist * 1.12, -0.22))
                    cam = bpy.context.active_object
                    cam.data.lens = 50.0
                    direction = (0.0, 0.0, -0.28)
                    cam.rotation_euler = mathutils.Vector((direction[0] - cam.location.x, direction[1] - cam.location.y, direction[2] - cam.location.z)).to_track_quat('-Z', 'Y').to_euler()
                    scene.camera = cam
                    cam.keyframe_insert(data_path="location", frame=1)
                    cam.location = (0.0, -cam_dist * 0.96, -0.22)
                    cam.keyframe_insert(data_path="location", frame=144)

                    scene.frame_set(80)
                    """);
                break;

            case "dragon":
                sb.AppendLine("""
                    scales = make_pbr_mat("DragonScales", (0.42, 0.055, 0.045, 1.0), color_variation=(0.14, 0.02, 0.02, 1.0), metallic=0.38, roughness=0.32, coat_weight=0.35, scale_voronoi=15.0, voronoi_strength=0.45, noise_scale=38.0, noise_strength=0.14)
                    armor_gold = make_pbr_mat("DragonGoldPlates", (0.82, 0.58, 0.22, 1.0), color_variation=(0.45, 0.28, 0.09, 1.0), metallic=0.90, roughness=0.26, coat_weight=0.25, scale_voronoi=10.0, voronoi_strength=0.20, noise_scale=28.0, noise_strength=0.10)
                    horn_mat = make_pbr_mat("ObsidianHorn", (0.13, 0.11, 0.10, 1.0), metallic=0.42, roughness=0.30, coat_weight=0.4, noise_scale=26.0, noise_strength=0.20)
                    eye_iris = make_pbr_mat("DragonEyeIris", (1.0, 0.52, 0.04, 1.0), metallic=0.1, roughness=0.06, emission=(1.0, 0.42, 0.03, 1.0), emission_strength=6.0)
                    eye_pupil = make_pbr_mat("DragonPupil", (0.01, 0.01, 0.01, 1.0), metallic=0.2, roughness=0.05, coat_weight=0.8)
                    mouth_dark = make_pbr_mat("MouthInterior", (0.16, 0.03, 0.03, 1.0), roughness=0.48, coat_weight=0.3)
                    fang_mat = make_pbr_mat("IvoryFang", (0.95, 0.91, 0.80, 1.0), roughness=0.18, coat_weight=0.45)
                    stone_mat = make_pbr_mat("StonePlinth", (0.07, 0.08, 0.11, 1.0), metallic=0.18, roughness=0.52, noise_scale=12.0, noise_strength=0.16)
                    ring_glow = make_pbr_mat("PlinthGlowRing", (1.0, 0.55, 0.12, 1.0), emission=(1.0, 0.46, 0.08, 1.0), emission_strength=3.2)
                    add_cyl("PedestalBase", (0.0, 0.55, -1.78), 2.35, 0.24, stone_mat, verts=64)
                    add_cyl("PedestalTop", (0.0, 0.55, -1.60), 1.98, 0.12, stone_mat, verts=64)
                    add_torus("PedestalRing", (0.0, 0.55, -1.56), 1.99, 0.025, ring_glow)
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
                    jaw_rings = [
                        ellipse_ring((0.0, 0.18, 0.05), 0.52, 0.28, segs=24, pitch=0.26, top_pinch=0.30),
                        ellipse_ring((0.0, -0.46, 0.02), 0.46, 0.22, segs=24, pitch=0.22),
                        ellipse_ring((0.0, -1.12, -0.02), 0.36, 0.18, segs=24, pitch=0.18),
                        ellipse_ring((0.0, -1.66, 0.00), 0.25, 0.13, segs=24, pitch=0.10),
                        ellipse_ring((0.0, -1.90, 0.04), 0.13, 0.08, segs=24, pitch=0.00),
                    ]
                    add_loft("DragonLowerJaw", jaw_rings, scales, cap_ends=True, subsurf=1)
                    add_sphere("InnerMouth", (0.0, -0.82, 0.22), 1.0, mouth_dark, segs=20, scale=(0.34, 0.62, 0.16), subsurf=1)
                    for i in range(6):
                        t = i / 5.0
                        add_sphere(f"BellyPlate_{i}", (0.0, (1.24 - t * 1.48) - 0.48, -1.24 + t * 1.22), 1.0, armor_gold, segs=20, scale=(0.64 - 0.18 * t, 0.24, 0.13), subsurf=1, rot=(0.48 - t * 0.22, 0.0, 0.0))
                    for i, (y, z, h, w) in enumerate([(-0.48, 0.94, 0.12, 0.14), (-1.05, 0.78, 0.10, 0.11), (-1.52, 0.68, 0.09, 0.09)]):
                        add_sphere(f"SnoutRidge_{i}", (0.0, y, z), 1.0, armor_gold, segs=18, scale=(w, 0.28, h), subsurf=1, rot=(-0.18, 0.0, 0.0))
                    for s in (-1, 1):
                        add_curved_horn(f"BrowCrest_{s}", [(s * 0.26, -0.92, 0.74), (s * 0.56, -0.46, 0.98), (s * 0.74, 0.06, 1.06), (s * 0.76, 0.44, 0.96)], [0.09, 0.15, 0.16, 0.09], scales, segs=16, ridge_amp=0.05, ridge_freq=2.0)
                        add_sphere(f"EyeIris_{s}", (s * 0.58, -0.44, 0.72), 1.0, eye_iris, segs=20, scale=(0.14, 0.14, 0.13))
                        add_sphere(f"EyePupil_{s}", (s * 0.635, -0.545, 0.72), 1.0, eye_pupil, segs=14, scale=(0.025, 0.05, 0.105), rot=(0.0, 0.0, s * -0.52))
                        add_sphere(f"NostrilFlare_{s}", (s * 0.24, -1.78, 0.60), 1.0, scales, segs=16, scale=(0.12, 0.17, 0.08), subsurf=1, rot=(0.15, s * 0.22, s * -0.22))
                        add_sphere(f"NostrilHole_{s}", (s * 0.23, -1.91, 0.58), 1.0, eye_pupil, segs=12, scale=(0.06, 0.06, 0.04))
                        add_curved_horn(f"MainHorn_{s}", [(s * 0.44, 0.26, 1.12), (s * 0.68, 0.74, 1.56), (s * 0.88, 1.38, 1.76), (s * 0.96, 1.98, 2.08)], [0.19, 0.14, 0.085, 0.016], horn_mat, segs=20, ridge_amp=0.10, ridge_freq=2.4)
                        add_curved_horn(f"TempleHorn_{s}", [(s * 0.66, 0.28, 0.52), (s * 0.96, 0.68, 0.62), (s * 1.14, 1.12, 0.80)], [0.13, 0.075, 0.014], armor_gold, segs=16, ridge_amp=0.07, ridge_freq=2.5)
                        add_curved_horn(f"JawSpike_{s}", [(s * 0.50, 0.12, 0.14), (s * 0.78, 0.48, 0.06), (s * 0.96, 0.86, 0.12)], [0.10, 0.055, 0.012], horn_mat, segs=14, ridge_amp=0.06, ridge_freq=2.2)
                        add_cone(f"UpperFangMain_{s}", (s * 0.30, -1.58, 0.20), 0.068, 0.008, 0.36, fang_mat, rot=(math.pi + 0.14, 0.0, 0.0), verts=16)
                        add_cone(f"UpperFangMid_{s}", (s * 0.41, -1.16, 0.24), 0.048, 0.008, 0.24, fang_mat, rot=(math.pi + 0.10, 0.0, 0.0), verts=14)
                        add_cone(f"UpperFangRear_{s}", (s * 0.46, -0.82, 0.26), 0.038, 0.008, 0.18, fang_mat, rot=(math.pi + 0.08, 0.0, 0.0), verts=12)
                        add_cone(f"LowerFangMain_{s}", (s * 0.23, -1.50, 0.14), 0.052, 0.008, 0.26, fang_mat, rot=(-0.18, 0.0, 0.0), verts=14)
                        add_cone(f"LowerFangMid_{s}", (s * 0.34, -1.04, 0.12), 0.040, 0.008, 0.19, fang_mat, rot=(-0.14, 0.0, 0.0), verts=12)
                    for i, (_, y, z, h) in enumerate([(0.0, 0.12, 1.38, 0.52), (0.0, 0.52, 1.24, 0.62), (0.0, 0.90, 0.88, 0.60), (0.0, 1.28, 0.32, 0.56), (0.0, 1.62, -0.30, 0.50), (0.0, 1.88, -0.92, 0.46)]):
                        add_curved_horn(f"Crest_{i}", [(0.0, y - 0.14, z - 0.18), (0.0, y + 0.04, z + h * 0.45), (0.0, y + 0.36, z + h * 0.82)], [0.10, 0.055, 0.012], armor_gold, segs=12, ridge_amp=0.03, ridge_freq=1.8)
                    setup_studio((5.6, -7.8, 2.35), (0.0, 0.08, 0.32), world_rgba=(0.012, 0.009, 0.018, 1.0), key_energy=940.0, rim_color=(1.0, 0.52, 0.18), lens=42.0)
                    """);
                break;

            case "car":
                sb.AppendLine("""
                    road = add_box("Road", (0, 0, -0.05), (14, 5, 0.05), make_mat("RoadMat", (0.12, 0.13, 0.15, 1), roughness=0.85))
                    body_mat = make_mat("CarPaint", (0.06, 0.42, 0.92, 1), metallic=0.65, roughness=0.2)
                    glass_mat = make_mat("Glass", (0.1, 0.18, 0.25, 1), metallic=0.1, roughness=0.05)
                    tire_mat = make_mat("Tire", (0.04, 0.04, 0.04, 1), roughness=0.8)
                    rim_mat = make_mat("Rim", (0.82, 0.85, 0.9, 1), metallic=0.9, roughness=0.2)
                    head_mat = make_mat("Headlight", (1, 0.98, 0.88, 1), emission=(1, 0.96, 0.78, 1))
                    tail_mat = make_mat("Taillight", (0.95, 0.08, 0.08, 1), emission=(1, 0.08, 0.06, 1))
                    add_box("CarChassis", (0, 0, 0.65), (2.2, 0.95, 0.36), body_mat)
                    add_box("CarCabin", (-0.15, 0, 1.2), (1.15, 0.82, 0.32), body_mat)
                    add_box("Windshield", (0.85, 0, 1.18), (0.28, 0.78, 0.27), glass_mat)
                    add_box("RearGlass", (-1.12, 0, 1.18), (0.24, 0.78, 0.27), glass_mat)
                    for sx in (-1.35, 1.35):
                        for sy in (-0.98, 0.98):
                            add_cyl(f"Wheel_{sx}_{sy}", (sx, sy, 0.42), 0.42, 0.3, tire_mat, rot=(math.pi/2, 0, 0))
                            add_cyl(f"Rim_{sx}_{sy}", (sx, sy * 1.03, 0.42), 0.24, 0.28, rim_mat, rot=(math.pi/2, 0, 0))
                    for sy in (-0.62, 0.62):
                        add_box(f"Headlight_{sy}", (2.22, sy, 0.72), (0.06, 0.18, 0.1), head_mat)
                        add_box(f"Taillight_{sy}", (-2.22, sy, 0.72), (0.06, 0.2, 0.09), tail_mat)
                    setup_studio((6.8, -6.5, 3.6), (0.0, 0.0, 0.85))
                    """);
                break;

            case "house":
                sb.AppendLine("""
                    add_box("Lawn", (0, 0, -0.08), (12, 12, 0.08), make_mat("Grass", (0.12, 0.45, 0.14, 1), roughness=0.9))
                    wall_mat = make_mat("Wall", (0.94, 0.9, 0.83, 1), roughness=0.75)
                    roof_mat = make_mat("Roof", (0.68, 0.18, 0.14, 1), roughness=0.6)
                    door_mat = make_mat("Door", (0.36, 0.2, 0.1, 1), roughness=0.55)
                    win_mat = make_mat("Window", (0.45, 0.78, 0.96, 1), metallic=0.1, roughness=0.08)
                    add_box("Foundation", (0, 0, 0.15), (3.4, 2.7, 0.15), make_mat("Stone", (0.45, 0.45, 0.47, 1)))
                    add_box("Walls", (0, 0, 1.55), (3.2, 2.5, 1.25), wall_mat)
                    roof = add_cone("Roof", (0, 0, 3.65), 3.9, 0.05, 1.85, roof_mat, verts=4)
                    roof.rotation_euler = (0, 0, math.pi / 4)
                    add_box("Door", (0, -2.52, 0.95), (0.55, 0.06, 0.85), door_mat)
                    for wx in (-1.75, 1.75):
                        add_box(f"Window_{wx}", (wx, -2.52, 1.65), (0.55, 0.05, 0.48), win_mat)
                    add_box("Chimney", (1.6, 0.7, 3.9), (0.35, 0.35, 0.9), make_mat("Brick", (0.52, 0.2, 0.15, 1)))
                    setup_studio((10.5, -11.5, 6.2), (0.0, 0.0, 1.8))
                    """);
                break;

            case "humanoid":
                sb.AppendLine("""
                    steel = make_pbr_mat("KnightSteel", (0.28, 0.35, 0.46, 1.0), color_variation=(0.14, 0.18, 0.25, 1.0), metallic=0.92, roughness=0.25, coat_weight=0.22, noise_scale=28.0, noise_strength=0.10)
                    gold = make_pbr_mat("ArmorTrim", (0.90, 0.71, 0.32, 1.0), metallic=0.95, roughness=0.20, coat_weight=0.30, noise_scale=32.0, noise_strength=0.06)
                    under = make_pbr_mat("UnderSuit", (0.09, 0.10, 0.13, 1.0), metallic=0.28, roughness=0.58, noise_scale=42.0, noise_strength=0.16)
                    cape_mat = make_pbr_mat("RoyalCape", (0.48, 0.05, 0.07, 1.0), metallic=0.08, roughness=0.68, noise_scale=22.0, noise_strength=0.12)
                    visor = make_pbr_mat("VisorGlow", (0.18, 0.86, 1.0, 1.0), emission=(0.14, 0.78, 1.0, 1.0), emission_strength=4.5)
                    blade_mat = make_pbr_mat("SwordBlade", (0.86, 0.90, 0.96, 1.0), metallic=0.98, roughness=0.12, coat_weight=0.3)
                    stone_mat = make_pbr_mat("StonePlinth", (0.08, 0.10, 0.14, 1.0), metallic=0.18, roughness=0.52, noise_scale=12.0, noise_strength=0.14)
                    ring_glow = make_pbr_mat("PlinthGlowRing", (0.20, 0.78, 1.0, 1.0), emission=(0.14, 0.70, 1.0, 1.0), emission_strength=2.8)
                    add_cyl("StageBase", (0.0, 0.0, -0.14), 2.25, 0.22, stone_mat, verts=64)
                    add_cyl("StageTop", (0.0, 0.0, -0.02), 1.92, 0.06, stone_mat, verts=64)
                    add_torus("StageRing", (0.0, 0.0, 0.01), 1.93, 0.022, ring_glow)
                    bpy.ops.object.armature_add(location=(0.0, 0.0, 0.0))
                    rig = bpy.context.active_object
                    rig.name = "KnightRig"
                    bpy.ops.object.mode_set(mode="EDIT")
                    eb = rig.data.edit_bones
                    eb.remove(eb[0])
                    def add_bone(nm, hd, tl, par=None):
                        b = eb.new(nm)
                        b.head = hd
                        b.tail = tl
                        if par is not None:
                            b.parent = par
                        return b
                    root_b = add_bone("Root", (0, 0, 0.96), (0, 0, 1.22))
                    spine_b = add_bone("Spine", (0, 0, 1.22), (0, 0, 2.04), root_b)
                    add_bone("Head", (0, 0, 2.06), (0, 0, 2.66), spine_b)
                    for side, s in (("L", 1.0), ("R", -1.0)):
                        ua = add_bone(f"UpperArm.{side}", (s * 0.56, 0, 1.92), (s * 0.64, 0, 1.44), spine_b)
                        add_bone(f"Forearm.{side}", (s * 0.64, 0, 1.44), (s * 0.68, 0, 0.96), ua)
                        th = add_bone(f"Thigh.{side}", (s * 0.22, 0, 0.96), (s * 0.23, 0, 0.52), root_b)
                        add_bone(f"Shin.{side}", (s * 0.23, 0, 0.52), (s * 0.23, 0, 0.06), th)
                    bpy.ops.object.mode_set(mode="OBJECT")
                    cuirass = add_loft("ChestCuirass", [horiz_ring((0, 0, 1.16), 0.30, 0.21, segs=24, front_pinch=0.08), horiz_ring((0, 0, 1.44), 0.38, 0.26, segs=24, front_pinch=0.14), horiz_ring((0, 0, 1.72), 0.45, 0.30, segs=24, front_pinch=0.18), horiz_ring((0, 0, 1.94), 0.42, 0.26, segs=24, front_pinch=0.10), horiz_ring((0, 0, 2.04), 0.22, 0.17, segs=24)], steel, cap_ends=True, subsurf=1)
                    chest_trim = add_box("ChestCrest", (0, -0.32, 1.68), (0.14, 0.045, 0.22), gold, bevel=0.02)
                    chest_core = add_sphere("ChestCore", (0, -0.365, 1.70), 1.0, visor, segs=16, scale=(0.065, 0.028, 0.065))
                    belt = add_box("Belt", (0, 0, 1.12), (0.34, 0.24, 0.065), gold, bevel=0.02)
                    pelvis = add_box("Pelvis", (0, 0, 0.98), (0.31, 0.21, 0.12), under, bevel=0.03)
                    fauld = add_loft("WaistTassets", [horiz_ring((0, 0, 1.12), 0.34, 0.24, segs=24, front_pinch=0.08), horiz_ring((0, 0, 0.86), 0.41, 0.28, segs=24, front_pinch=0.10)], steel, cap_ends=False, subsurf=1)
                    neck = add_cyl("Neck", (0, 0, 2.07), 0.135, 0.18, under)
                    cape = add_loft("KnightCape", [[(-0.40, 0.26, 1.94), (-0.18, 0.29, 1.96), (0.18, 0.29, 1.96), (0.40, 0.26, 1.94)], [(-0.48, 0.39, 1.42), (-0.18, 0.43, 1.42), (0.18, 0.43, 1.42), (0.48, 0.39, 1.42)], [(-0.56, 0.52, 0.86), (-0.20, 0.56, 0.84), (0.20, 0.56, 0.84), (0.56, 0.52, 0.86)], [(-0.66, 0.66, 0.32), (-0.22, 0.70, 0.28), (0.22, 0.70, 0.28), (0.66, 0.66, 0.32)]], cape_mat, cap_ends=False, subsurf=1)
                    helmet = add_loft("Helmet", [horiz_ring((0, -0.01, 2.10), 0.19, 0.21, segs=24, front_pinch=0.14), horiz_ring((0, -0.01, 2.34), 0.23, 0.25, segs=24, front_pinch=0.18), horiz_ring((0, 0.00, 2.54), 0.21, 0.23, segs=24, front_pinch=0.14), horiz_ring((0, 0.01, 2.66), 0.12, 0.14, segs=24)], steel, cap_ends=True, subsurf=1)
                    visor_h = add_box("VisorH", (0, -0.27, 2.38), (0.145, 0.04, 0.025), visor, bevel=0.006)
                    visor_v = add_box("VisorV", (0, -0.28, 2.28), (0.024, 0.035, 0.105), visor, bevel=0.006)
                    helm_trim = add_box("HelmTrim", (0, -0.25, 2.425), (0.175, 0.045, 0.022), gold, bevel=0.006)
                    plume = add_curved_horn("HelmetPlume", [(0.0, -0.08, 2.62), (0.0, 0.08, 2.86), (0.0, 0.34, 2.80), (0.0, 0.45, 2.50)], [0.042, 0.072, 0.056, 0.020], gold, segs=12, ridge_amp=0.02, ridge_freq=1.5)
                    parts = [(cuirass, "Spine"), (chest_trim, "Spine"), (chest_core, "Spine"), (cape, "Spine"), (neck, "Spine"), (belt, "Root"), (pelvis, "Root"), (fauld, "Root"), (helmet, "Head"), (visor_h, "Head"), (visor_v, "Head"), (helm_trim, "Head"), (plume, "Head")]
                    for side, s in (("L", 1.0), ("R", -1.0)):
                        parts.extend([
                            (add_sphere(f"PauldronTop_{side}", (s * 0.56, 0, 1.94), 1.0, steel, segs=20, scale=(0.23, 0.24, 0.16), subsurf=1, rot=(0, s * 0.28, 0)), f"UpperArm.{side}"),
                            (add_sphere(f"PauldronGold_{side}", (s * 0.62, 0, 1.84), 1.0, gold, segs=20, scale=(0.21, 0.22, 0.08), subsurf=1, rot=(0, s * 0.38, 0)), f"UpperArm.{side}"),
                            (add_cyl(f"UpperArm_{side}", (s * 0.60, 0, 1.66), 0.115, 0.44, under), f"UpperArm.{side}"),
                            (add_sphere(f"Elbow_{side}", (s * 0.64, 0, 1.44), 1.0, gold, segs=14, scale=(0.105, 0.11, 0.09)), f"Forearm.{side}"),
                            (add_cyl(f"Forearm_{side}", (s * 0.66, 0, 1.20), 0.105, 0.44, steel), f"Forearm.{side}"),
                            (add_sphere(f"Gauntlet_{side}", (s * 0.68, -0.02, 0.96), 1.0, gold, segs=14, scale=(0.09, 0.10, 0.10)), f"Forearm.{side}"),
                            (add_cyl(f"Thigh_{side}", (s * 0.22, 0, 0.74), 0.14, 0.46, steel), f"Thigh.{side}"),
                            (add_sphere(f"KneePad_{side}", (s * 0.23, -0.14, 0.52), 1.0, gold, segs=14, scale=(0.105, 0.075, 0.11)), f"Shin.{side}"),
                            (add_cyl(f"Shin_{side}", (s * 0.23, 0, 0.29), 0.12, 0.46, steel), f"Shin.{side}"),
                            (add_box(f"Boot_{side}", (s * 0.23, -0.09, 0.075), (0.125, 0.22, 0.075), gold, bevel=0.025), f"Shin.{side}"),
                        ])
                    sw_anchor = mathutils.Vector((-0.68, -0.02, 0.96))
                    sw_dir = mathutils.Vector((0.0, -0.96, 0.28)).normalized()
                    sw_rot = sw_dir.to_track_quat("-Y", "Z").to_euler()
                    sw_cyl_rot = sw_dir.to_track_quat("Z", "Y").to_euler()
                    for sw in (add_sphere("SwordPommel", tuple(sw_anchor - sw_dir * 0.17), 0.048, gold, segs=14), add_cyl("SwordHilt", tuple(sw_anchor), 0.026, 0.30, under, rot=sw_cyl_rot), add_box("SwordGuard", tuple(sw_anchor + sw_dir * 0.16), (0.19, 0.030, 0.032), gold, bevel=0.010, rot=sw_rot), add_box("SwordBlade", tuple(sw_anchor + sw_dir * 0.72), (0.052, 0.56, 0.015), blade_mat, bevel=0.008, rot=sw_rot), add_cone("SwordTip", tuple(sw_anchor + sw_dir * 1.40), 0.052, 0.005, 0.28, blade_mat, rot=sw_cyl_rot, verts=4)):
                        parts.append((sw, "Forearm.R"))
                    for obj, bn in parts:
                        wm = obj.matrix_world.copy()
                        obj.parent = rig
                        obj.parent_type = "BONE"
                        obj.parent_bone = bn
                        bpy.context.view_layer.update()
                        obj.matrix_world = wm
                    sc = bpy.context.scene
                    sc.frame_start = 1
                    sc.frame_end = 32
                    sc.render.fps = 24
                    bpy.context.view_layer.objects.active = rig
                    bpy.ops.object.mode_set(mode="POSE")
                    for frame, tl, tr, al, ar, kl, kr in [(1, 0.36, -0.36, -0.30, 0.24, 0.10, 0.24), (9, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0), (17, -0.36, 0.36, 0.30, -0.24, 0.24, 0.10), (25, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0), (32, 0.36, -0.36, -0.30, 0.24, 0.10, 0.24)]:
                        sc.frame_set(frame)
                        for bnm, ang in [("Thigh.L", tl), ("Thigh.R", tr), ("UpperArm.L", al), ("UpperArm.R", ar), ("Shin.L", kl), ("Shin.R", kr)]:
                            pb = rig.pose.bones[bnm]
                            pb.rotation_mode = "XYZ"
                            pb.rotation_euler = (ang, 0.0, 0.0)
                            pb.keyframe_insert(data_path="rotation_euler", frame=frame)
                    bpy.ops.object.mode_set(mode="OBJECT")
                    sc.frame_set(1)
                    setup_studio((4.8, -7.8, 2.30), (0.0, -0.10, 1.38), world_rgba=(0.010, 0.015, 0.028, 1.0), key_energy=880.0, rim_color=(0.35, 0.78, 1.0), lens=40.0)
                    """);
                break;

            case "city":
                sb.AppendLine("""
                    add_box("Ground", (0, 0, -0.05), (16, 16, 0.05), make_mat("Asphalt", (0.15, 0.16, 0.18, 1), roughness=0.9))
                    colors = [(0.3, 0.52, 0.78, 1), (0.58, 0.62, 0.68, 1), (0.2, 0.36, 0.52, 1), (0.76, 0.72, 0.66, 1)]
                    mats = [make_mat(f"BldgMat_{i}", c, metallic=0.25, roughness=0.35) for i, c in enumerate(colors)]
                    heights = [[2.2, 4.5, 3.0, 5.2], [3.8, 7.6, 6.1, 2.8], [5.4, 8.8, 4.2, 3.6], [2.0, 3.5, 4.9, 2.4]]
                    for ix in range(4):
                        for iy in range(4):
                            h = heights[ix][iy]
                            x = (ix - 1.5) * 4.2
                            y = (iy - 1.5) * 4.2
                            add_box(f"Tower_{ix}_{iy}", (x, y, h / 2.0), (1.35, 1.35, h / 2.0), mats[(ix + iy) % len(mats)])
                    setup_studio((18.0, -20.0, 14.0), (0.0, 0.0, 3.0))
                    """);
                break;

            case "tree":
                sb.AppendLine("""
                    add_box("Ground", (0, 0, -0.05), (10, 10, 0.05), make_mat("Grass", (0.14, 0.42, 0.12, 1), roughness=0.9))
                    bark = make_mat("Bark", (0.32, 0.2, 0.1, 1), roughness=0.9)
                    leaf1 = make_mat("Leaf1", (0.12, 0.52, 0.16, 1), roughness=0.7)
                    leaf2 = make_mat("Leaf2", (0.18, 0.66, 0.2, 1), roughness=0.65)
                    def plant_tree(name, x, y, s=1.0):
                        add_cyl(f"{name}_Trunk", (x, y, 1.2 * s), 0.24 * s, 2.4 * s, bark)
                        add_sphere(f"{name}_CrownA", (x, y, 2.9 * s), 1.15 * s, leaf1)
                        add_sphere(f"{name}_CrownB", (x + 0.55 * s, y + 0.2 * s, 2.5 * s), 0.78 * s, leaf2)
                        add_sphere(f"{name}_CrownC", (x - 0.55 * s, y - 0.25 * s, 2.4 * s), 0.8 * s, leaf2)
                    plant_tree("HeroTree", 0, 0, 1.2)
                    plant_tree("Tree2", -3.4, 2.2, 0.9)
                    plant_tree("Tree3", 3.2, 1.8, 0.85)
                    setup_studio((9.5, -10.5, 5.2), (0.0, 0.0, 2.0))
                    """);
                break;

            case "rocket":
                sb.AppendLine("""
                    add_cyl("Pad", (0, 0, 0.12), 2.5, 0.24, make_mat("PadMat", (0.28, 0.29, 0.32, 1), roughness=0.7))
                    white = make_mat("Hull", (0.94, 0.95, 0.97, 1), metallic=0.25, roughness=0.25)
                    red = make_mat("Fin", (0.88, 0.16, 0.14, 1), metallic=0.35, roughness=0.3)
                    dark = make_mat("Nozzle", (0.12, 0.13, 0.15, 1), metallic=0.8, roughness=0.35)
                    add_cyl("Body", (0, 0, 2.8), 0.72, 4.4, white, verts=32)
                    add_cone("Nose", (0, 0, 5.85), 0.72, 0.02, 1.7, red, verts=32)
                    add_cone("Nozzle", (0, 0, 0.45), 0.5, 0.32, 0.65, dark, verts=24)
                    for i in range(4):
                        ang = i * (math.pi / 2)
                        fin = add_box(f"Fin_{i}", (math.cos(ang) * 0.9, math.sin(ang) * 0.9, 1.15), (0.38, 0.06, 0.62), red)
                        fin.rotation_euler = (0, 0, ang)
                    add_sphere("Window", (0, -0.71, 3.6), 0.24, make_mat("Por", (0.22, 0.72, 1.0, 1), emission=(0.15, 0.5, 0.95, 1)))
                    setup_studio((8.0, -9.0, 4.8), (0.0, 0.0, 2.9))
                    """);
                break;

            case "game_level":
                sb.AppendLine("""
                    add_box("BaseGround", (0, 0, -0.2), (12, 12, 0.2), make_mat("Terrain", (0.16, 0.36, 0.18, 1), roughness=0.9))
                    plat = make_mat("Platform", (0.22, 0.48, 0.88, 1), roughness=0.35)
                    coin = make_mat("Coin", (1.0, 0.82, 0.1, 1), metallic=0.9, roughness=0.18, emission=(0.8, 0.6, 0.0, 1))
                    goal = make_mat("Goal", (0.15, 0.95, 0.45, 1), emission=(0.15, 0.95, 0.45, 1))
                    for i, (x, y, z) in enumerate([(0, -6, 0.5), (0, -2, 1.2), (2.5, 2, 2.0), (0, 6, 2.8)]):
                        add_box(f"Platform_{i}", (x, y, z), (2.0, 1.5, 0.25), plat)
                        add_cyl(f"Coin_{i}", (x, y, z + 0.9), 0.35, 0.12, coin, rot=(math.pi/2, 0, 0))
                    add_box("GoalArch", (0, 6.8, 4.2), (1.2, 0.2, 1.2), goal)
                    add_cyl("SpawnPlayer", (0, -6, 1.5), 0.4, 1.2, make_mat("Player", (0.95, 0.3, 0.2, 1)))
                    setup_studio((13.0, -14.0, 9.0), (0.0, 0.0, 1.8))
                    """);
                break;

            case "vfx":
                sb.AppendLine("""
                    # Cinematic animated VFX energy portal / burst shot (Blender 3.6 - 5.3 compatible)
                    sc = bpy.context.scene
                    sc.frame_start = 1
                    sc.frame_end = 120
                    sc.render.fps = 24
                    ground_m = make_pbr_mat("ObsidianGround", (0.04, 0.05, 0.08, 1.0), metallic=0.55, roughness=0.18, noise_scale=18.0, noise_strength=0.10)
                    add_box("Floor", (0.0, 0.0, -0.05), (9.0, 9.0, 0.05), ground_m)
                    core_m = make_pbr_mat("PlasmaCore", (0.18, 0.85, 1.0, 1.0), metallic=0.1, roughness=0.05, emission=(0.20, 0.82, 1.0, 1.0), emission_strength=9.0)
                    halo_m = make_pbr_mat("ShockHalo", (0.65, 0.25, 1.0, 1.0), metallic=0.0, roughness=0.1, emission=(0.65, 0.22, 1.0, 1.0), emission_strength=4.5)
                    ember_m = make_pbr_mat("VfxEmber", (1.0, 0.52, 0.12, 1.0), emission=(1.0, 0.45, 0.08, 1.0), emission_strength=8.0)
                    core = add_sphere("Vfx_Core", (0.0, 0.0, 1.7), 0.62, core_m, segs=32, subsurf=1)
                    ring_specs = [("Vfx_Ring_A", 1.15, 0.06, (0.4, 0.2, 0.0), 0.0, 6.28), ("Vfx_Ring_B", 1.55, 0.045, (1.1, -0.5, 0.3), 0.5, -5.78), ("Vfx_Ring_C", 1.95, 0.035, (-0.7, 0.9, -0.2), 0.2, 6.48)]
                    for rn, mr, mnr, rot0, rz0, rz1 in ring_specs:
                        rg = add_torus(rn, (0.0, 0.0, 1.7), mr, mnr, halo_m if rn != "Vfx_Ring_C" else core_m, rot=rot0)
                        rg.rotation_euler = rot0
                        rg.keyframe_insert(data_path="rotation_euler", frame=1)
                        rg.rotation_euler = (rot0[0] + 3.14, rot0[1] + 1.57, rz1)
                        rg.keyframe_insert(data_path="rotation_euler", frame=120)
                    core.scale = (0.85, 0.85, 0.85)
                    core.keyframe_insert(data_path="scale", frame=1)
                    core.scale = (1.18, 1.18, 1.18)
                    core.keyframe_insert(data_path="scale", frame=60)
                    core.scale = (0.90, 0.90, 0.90)
                    core.keyframe_insert(data_path="scale", frame=120)
                    for i in range(18):
                        ang = i * (2.0 * math.pi / 18.0)
                        rad = 0.85 + (i % 4) * 0.42
                        z0 = 0.35 + (i % 5) * 0.45
                        sp = add_sphere(f"Vfx_Spark_{i}", (math.cos(ang) * rad, math.sin(ang) * rad, z0), 0.045 + (i % 3) * 0.015, ember_m, segs=12)
                        sp.keyframe_insert(data_path="location", frame=1)
                        sp.location = (math.cos(ang + 1.2) * (rad + 0.55), math.sin(ang + 1.2) * (rad + 0.55), z0 + 1.85)
                        sp.keyframe_insert(data_path="location", frame=120)
                    setup_studio((5.4, -6.2, 2.9), (0.0, 0.0, 1.55), world_rgba=(0.008, 0.010, 0.024, 1.0), key_energy=320.0, rim_color=(0.55, 0.25, 1.0), lens=38.0)
                    sc.frame_set(30)
                    """);
                break;

            case "chair":
                sb.AppendLine("""
                    # Detailed parametric studio chair (4 tapered legs, stretchers, beveled wood seat, angled backrest & slats, framed studio lighting)
                    floor_m = make_pbr_mat("StudioFloor", (0.14, 0.16, 0.20, 1.0), roughness=0.72)
                    add_box("Floor", (0.0, 0.0, -0.02), (4.0, 4.0, 0.02), floor_m)
                    wood_m = make_pbr_mat("ChairWalnut", (0.36, 0.19, 0.08, 1.0), roughness=0.36, coat_weight=0.22, noise_scale=16.0, noise_strength=0.10)
                    cushion_m = make_pbr_mat("SeatCushion", (0.14, 0.26, 0.44, 1.0), roughness=0.78, noise_scale=38.0, noise_strength=0.12)
                    # Seat base + cushion (Z = 0.46 m ergonomic chair height)
                    add_box("Chair_SeatFrame", (0.0, 0.0, 0.44), (0.24, 0.23, 0.024), wood_m, bevel=0.008)
                    add_box("Chair_Cushion", (0.0, -0.01, 0.478), (0.22, 0.21, 0.022), cushion_m, bevel=0.016)
                    # 4 slightly tapered cylindrical legs seated cleanly on Z = 0
                    for idx, (lx, ly) in enumerate([(-0.19, -0.18), (0.19, -0.18), (-0.19, 0.18), (0.19, 0.18)]):
                        add_cone(f"Chair_Leg_{idx+1}", (lx, ly, 0.22), 0.016, 0.022, 0.44, wood_m, verts=20)
                    # Lower cross-stretchers connecting left/right and back legs
                    add_cyl("Chair_Stretcher_Left", (-0.19, 0.0, 0.14), 0.010, 0.36, wood_m, rot=(math.pi / 2, 0, 0), verts=16)
                    add_cyl("Chair_Stretcher_Right", (0.19, 0.0, 0.14), 0.010, 0.36, wood_m, rot=(math.pi / 2, 0, 0), verts=16)
                    add_cyl("Chair_Stretcher_Back", (0.0, 0.18, 0.14), 0.010, 0.38, wood_m, rot=(0, math.pi / 2, 0), verts=16)
                    # Angled rear backrest stiles + top curved rail + 3 vertical spindles
                    for sx in (-0.19, 0.19):
                        add_box(f"Chair_BackStile_{'L' if sx < 0 else 'R'}", (sx, 0.205, 0.69), (0.022, 0.020, 0.26), wood_m, bevel=0.006, rot=(-0.10, 0.0, 0.0))
                    add_box("Chair_BackTopRail", (0.0, 0.23, 0.92), (0.22, 0.020, 0.048), wood_m, bevel=0.010, rot=(-0.10, 0.0, 0.0))
                    add_box("Chair_BackMidRail", (0.0, 0.21, 0.68), (0.20, 0.015, 0.022), wood_m, bevel=0.006, rot=(-0.10, 0.0, 0.0))
                    for sp_x in (-0.09, 0.0, 0.09):
                        add_cyl(f"Chair_Spindle_{sp_x}", (sp_x, 0.218, 0.78), 0.0085, 0.26, wood_m, rot=(-0.10, 0.0, 0.0), verts=16)
                    setup_studio((1.35, -1.65, 1.05), (0.0, 0.0, 0.48), key_energy=180.0, lens=42.0)
                    """);
                break;

            case "room":
                sb.AppendLine("""
                    add_box("Floor", (0, 0, -0.05), (5, 5, 0.05), make_mat("WoodFloor", (0.48, 0.3, 0.16, 1), roughness=0.55))
                    wall_m = make_mat("Wall", (0.92, 0.92, 0.94, 1), roughness=0.8)
                    add_box("BackWall", (0, 5, 2.0), (5, 0.1, 2.0), wall_m)
                    add_box("LeftWall", (-5, 0, 2.0), (0.1, 5, 2.0), wall_m)
                    table_m = make_mat("Table", (0.62, 0.4, 0.22, 1), roughness=0.45)
                    add_box("TableTop", (0, 0, 0.95), (1.6, 0.9, 0.08), table_m)
                    for lx in (-1.35, 1.35):
                        for ly in (-0.7, 0.7):
                            add_box(f"Leg_{lx}_{ly}", (lx, ly, 0.45), (0.08, 0.08, 0.45), table_m)
                    add_cyl("LampShade", (0, 0, 1.35), 0.28, 0.3, make_mat("Lamp", (1, 0.95, 0.78, 1), emission=(1, 0.9, 0.65, 1)))
                    setup_studio((6.8, -7.2, 4.2), (0.0, 0.5, 1.2))
                    """);
                break;

            default:
                sb.AppendLine("""
                    add_box("Stage", (0, 0, -0.08), (8, 8, 0.08), make_mat("StageMat", (0.14, 0.16, 0.2, 1), roughness=0.6))
                    primary = make_mat("Primary", (0.12, 0.58, 0.98, 1), metallic=0.65, roughness=0.18)
                    accent = make_mat("Accent", (0.95, 0.55, 0.12, 1), metallic=0.8, roughness=0.22)
                    bpy.ops.mesh.primitive_torus_add(location=(0, 0, 1.45), major_radius=1.1, minor_radius=0.28)
                    assign(bpy.context.active_object, primary)
                    add_sphere("Core", (0, 0, 1.45), 0.62, accent, segs=32)
                    setup_studio((6.2, -6.8, 3.8), (0.0, 0.0, 1.35))
                    """);
                break;
        }

        sb.AppendLine();
        sb.AppendLine($"bpy.ops.wm.save_as_mainfile(filepath=r\"{EscapePythonRaw(blendPath)}\")");
        if (exportGlb)
        {
            sb.AppendLine($"bpy.ops.export_scene.gltf(filepath=r\"{EscapePythonRaw(glbPath)}\", export_format='GLB')");
        }
        if (!string.IsNullOrWhiteSpace(renderPreviewPath))
        {
            sb.AppendLine("bpy.context.scene.render.resolution_x = 1280");
            sb.AppendLine("bpy.context.scene.render.resolution_y = 720");
            sb.AppendLine($"bpy.context.scene.render.filepath = r\"{EscapePythonRaw(renderPreviewPath)}\"");
            sb.AppendLine("bpy.ops.render.render(write_still=True)");
            var reportPath = Path.Combine(projectDir, "quality_report.json");
            sb.AppendLine(BuildQualityReportSnippet(reportPath));
        }
        sb.AppendLine(BuildViewportFramingSnippet());

        return (sb.ToString(), kind, blendPath, glbPath);
    }

    public static string BuildViewportFramingSnippet() =>
        """
        try:
            bpy.ops.object.select_all(action='DESELECT')
            for _o in bpy.context.scene.objects:
                if _o.type == 'MESH' and _o.name.lower() not in ('floor', 'ground', 'stage', 'baseground'):
                    _o.select_set(True)
            for _w in bpy.context.window_manager.windows:
                for _a in _w.screen.areas:
                    if _a.type == 'VIEW_3D':
                        for _sp in _a.spaces:
                            if _sp.type == 'VIEW_3D':
                                _sp.shading.type = 'MATERIAL'
                                _sp.shading.use_scene_lights = True
                                _sp.shading.use_scene_world = True
                        _reg = next((r for r in _a.regions if r.type == 'WINDOW'), None)
                        if _reg is not None:
                            with bpy.context.temp_override(window=_w, area=_a, region=_reg):
                                try:
                                    bpy.ops.view3d.view_selected()
                                except Exception:
                                    if bpy.context.scene.camera is not None:
                                        bpy.ops.view3d.view_camera()
                                    else:
                                        bpy.ops.view3d.view_all()
        except Exception:
            pass
        """;

    public static string DetectTemplateKind(string? prompt)
    {
        var p = (prompt ?? "").ToLowerInvariant();
        if (p.Contains("ramayan") || p.Contains("రామాయణ") || p.Contains("title") || p.Contains("టైటిల్") || p.Contains("logo") || p.Contains("లోగో") || p.Contains("arrow") || p.Contains("బాణం") || p.Contains("bow") || p.Contains("ధనుస్"))
            return "cinematic_title";
        if (p.Contains("dragon") || p.Contains("డ్రాగన్"))
            return "dragon";
        if (p.Contains("car") || p.Contains("vehicle") || p.Contains("కారు") || p.Contains("కార్"))
            return "car";
        if (p.Contains("house") || p.Contains("home") || p.Contains("villa") || p.Contains("ఇల్లు"))
            return "house";
        if (p.Contains("city") || p.Contains("building") || p.Contains("tower") || p.Contains("నగరం"))
            return "city";
        if (p.Contains("tree") || p.Contains("forest") || p.Contains("nature") || p.Contains("చెట్టు"))
            return "tree";
        if (p.Contains("knight") || p.Contains("armature") || p.Contains("walk cycle") || p.Contains("rigged") || p.Contains("నైట్") || Regex.IsMatch(p, @"\brig\b") || p.Contains("robot") || p.Contains("human") || p.Contains("character") || p.Contains("person") || p.Contains("హ్యూమన్") || p.Contains("రోబో"))
            return "humanoid";
        if (p.Contains("rocket") || p.Contains("spaceship") || p.Contains("రాకెట్"))
            return "rocket";
        if (p.Contains("game") || p.Contains("level") || p.Contains("platform") || p.Contains("island") || p.Contains("గేమ్"))
            return "game_level";
        if (p.Contains("vfx") || p.Contains("వీఎఫ్ఎక్స్") || p.Contains("విఎఫ్ఎక్స్") || p.Contains("explosion") || p.Contains("plasma") || p.Contains("portal") || p.Contains("magic") || p.Contains("energy"))
            return "vfx";
        if (p.Contains("chair") || p.Contains("కుర్చీ") || p.Contains("కుర్చి") || p.Contains("kursi") || p.Contains("seat"))
            return "chair";
        if (p.Contains("room") || p.Contains("table") || p.Contains("furniture"))
            return "room";
        return "showcase";
    }

    public static string? TryExtractEditInstruction(string? prompt)
    {
        if (string.IsNullOrWhiteSpace(prompt)) return null;
        var raw = prompt.Trim();
        if (raw.StartsWith("__edit__:", StringComparison.OrdinalIgnoreCase))
            return raw["__edit__:".Length..].Trim();
        var m = Regex.Match(raw, @"^(?:edit|modify|recolor|relight|tweak|change)\s+(?:the\s+|my\s+|last\s+|latest\s+)?(?:blender\s+)?(?:model|scene|object|dragon|knight)?\s*(?:to|with|and)?\s*(.+)$", RegexOptions.IgnoreCase);
        if (m.Success && raw.Contains("blender", StringComparison.OrdinalIgnoreCase))
            return m.Groups[1].Value.Trim();
        return null;
    }

    public static string? FindLatestBlendFile()
    {
        if (!Directory.Exists(ProjectsRoot)) return null;
        try
        {
            return Directory.EnumerateFiles(ProjectsRoot, "*.blend", SearchOption.AllDirectories)
                .Select(p => new FileInfo(p))
                .OrderByDescending(f => f.LastWriteTimeUtc)
                .FirstOrDefault()?.FullName;
        }
        catch { return null; }
    }

    public static string BuildEditSceneScript(
        string sourceBlendPath,
        string editPrompt,
        string outputBlendPath,
        string? outputGlbPath = null,
        string? renderPreviewPath = null,
        string? reportPath = null)
    {
        var sb = new StringBuilder();
        sb.AppendLine("import bpy");
        sb.AppendLine("import mathutils");
        sb.AppendLine($"bpy.ops.wm.open_mainfile(filepath=r\"{EscapePythonRaw(sourceBlendPath)}\")");
        sb.AppendLine($"PROMPT = \"{EscapePythonRaw((editPrompt ?? "").ToLowerInvariant())}\"");
        sb.AppendLine("""
            p = PROMPT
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
                skip_tokens = ("eye", "iris", "pupil", "mouth", "visor", "glow", "ring", "pedestal", "floor", "stage", "plinth", "fang", "ivory", "stone", "base", "horn", "blade")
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
            for eng in ("BLENDER_EEVEE", "BLENDER_EEVEE_NEXT"):
                try:
                    bpy.context.scene.render.engine = eng
                    break
                except Exception:
                    pass
            """);
        sb.AppendLine($"bpy.ops.wm.save_as_mainfile(filepath=r\"{EscapePythonRaw(outputBlendPath)}\")");
        if (!string.IsNullOrWhiteSpace(outputGlbPath))
            sb.AppendLine($"bpy.ops.export_scene.gltf(filepath=r\"{EscapePythonRaw(outputGlbPath)}\", export_format='GLB')");
        if (!string.IsNullOrWhiteSpace(renderPreviewPath))
        {
            sb.AppendLine("bpy.context.scene.render.resolution_x = 1280");
            sb.AppendLine("bpy.context.scene.render.resolution_y = 720");
            sb.AppendLine("bpy.context.scene.render.image_settings.file_format = 'PNG'");
            sb.AppendLine($"bpy.context.scene.render.filepath = r\"{EscapePythonRaw(renderPreviewPath)}\"");
            sb.AppendLine("bpy.ops.render.render(write_still=True)");
        }
        if (!string.IsNullOrWhiteSpace(reportPath))
            sb.AppendLine(BuildQualityReportSnippet(reportPath));
        sb.AppendLine(BuildViewportFramingSnippet());
        return sb.ToString();
    }

    public static string BuildQualityReportSnippet(string reportPath)
    {
        var escaped = EscapePythonRaw(reportPath);
        return $$"""
            import json
            _meshes = [o for o in bpy.context.scene.objects if o.type == 'MESH']
            _arms = [o for o in bpy.context.scene.objects if o.type == 'ARMATURE']
            _no_mat = [o.name for o in _meshes if not o.data.materials]
            _report = {
                "ok": len(_meshes) > 0 and len(_no_mat) == 0 and bpy.context.scene.camera is not None,
                "blenderVersion": bpy.app.version_string,
                "meshCount": len(_meshes),
                "totalVertices": sum(len(o.data.vertices) for o in _meshes),
                "totalPolygons": sum(len(o.data.polygons) for o in _meshes),
                "materialCount": len(bpy.data.materials),
                "meshesWithoutMaterial": _no_mat,
                "armatureCount": len(_arms),
                "boneCount": sum(len(a.data.bones) for a in _arms),
                "frameRange": [bpy.context.scene.frame_start, bpy.context.scene.frame_end],
            }
            with open(r"{{escaped}}", "w", encoding="utf-8") as _rf:
                json.dump(_report, _rf, indent=2)
            print("NEXPILOT_QUALITY_REPORT", json.dumps(_report))
            """;
    }

    public static string? FindLatestDownloaded3DAsset(string? query = null)
    {
        var dirs = new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"),
            ProjectsRoot
        };
        var candidates = new List<FileInfo>();
        foreach (var dir in dirs)
        {
            if (!Directory.Exists(dir)) continue;
            try
            {
                foreach (var file in Directory.EnumerateFiles(dir, "*.*", SearchOption.AllDirectories).Take(400))
                {
                    var ext = Path.GetExtension(file);
                    if (!AssetExtensions.Contains(ext, StringComparer.OrdinalIgnoreCase)) continue;
                    candidates.Add(new FileInfo(file));
                }
            }
            catch { }
        }
        if (candidates.Count == 0) return null;

        if (!string.IsNullOrWhiteSpace(query))
        {
            var needle = query.Trim();
            var matched = candidates
                .Where(f => f.Name.Contains(needle, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(f => f.LastWriteTimeUtc)
                .FirstOrDefault();
            if (matched is not null) return matched.FullName;
        }
        return candidates.OrderByDescending(f => f.LastWriteTimeUtc).FirstOrDefault()?.FullName;
    }

    public static string BuildImportAssetScript(string assetPath)
    {
        var ext = Path.GetExtension(assetPath).ToLowerInvariant();
        var escaped = EscapePythonRaw(assetPath);
        string op = ext switch
        {
            ".glb" or ".gltf" => $"bpy.ops.import_scene.gltf(filepath=r\"{escaped}\")",
            ".fbx" => $"bpy.ops.import_scene.fbx(filepath=r\"{escaped}\")",
            ".obj" => $"bpy.ops.wm.obj_import(filepath=r\"{escaped}\")",
            ".blend" => $"bpy.ops.wm.open_mainfile(filepath=r\"{escaped}\")",
            _ => ""
        };
        return $"import bpy\n{op}\n";
    }

    public static async Task<BlenderRunResult> ExecuteScriptAsync(
        string script,
        string? expectedOutputPath,
        bool background,
        CancellationToken ct,
        string? projectDir = null,
        string? glbPath = null)
    {
        var (safe, reason) = SafetyGuard.ValidateBlenderScript(script);
        if (!safe)
            return new BlenderRunResult(false, $"Refused unsafe Blender script: {reason}");

        var targetDir = projectDir ?? Path.Combine(ProjectsRoot, $"job-{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..6]}");
        Directory.CreateDirectory(targetDir);
        var scriptPath = Path.Combine(targetDir, "scene_script.py");
        await File.WriteAllTextAsync(scriptPath, script, ct);

        var blenderExe = FindBlenderExecutable();
        if (blenderExe is null)
            return new BlenderRunResult(false,
                $"Saved your Blender script at {scriptPath}, but Blender is not installed on this PC. Install Blender from blender.org or run: winget install --id BlenderFoundation.Blender --exact",
                scriptPath, expectedOutputPath, glbPath);

        // Always execute modeling & save/export silently in --background FIRST so:
        // 1) We NEVER falsely say "built!" if Python fails, and
        // 2) We NEVER spawn duplicate Blender windows when the user already has Blender open!
        var bgArgs = $"--background --python \"{scriptPath}\"";
        try
        {
            var psi = new ProcessStartInfo(blenderExe, bgArgs)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            using var proc = Process.Start(psi);
            if (proc is null)
                return new BlenderRunResult(false, "Could not start Blender.", scriptPath, expectedOutputPath, glbPath);

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromMinutes(3));
            var errTask = proc.StandardError.ReadToEndAsync(timeoutCts.Token);
            var outTask = proc.StandardOutput.ReadToEndAsync(timeoutCts.Token);
            await proc.WaitForExitAsync(timeoutCts.Token);
            var errText = await errTask;
            _ = await outTask;

            if (proc.ExitCode != 0)
                return new BlenderRunResult(false, $"Blender exited with code {proc.ExitCode}.", scriptPath, expectedOutputPath, glbPath, errText);

            if (!string.IsNullOrWhiteSpace(expectedOutputPath) && (!File.Exists(expectedOutputPath) || new FileInfo(expectedOutputPath).Length == 0))
                return new BlenderRunResult(false, "Blender finished, but the expected output file was not created.", scriptPath, expectedOutputPath, glbPath, errText);

            // If visible mode was requested AND we verified a .blend file exists, live-reload it
            // inside the ONE existing NexPilot Blender window (zero duplicate Blender windows/tabs!).
            if (!background && !string.IsNullOrWhiteSpace(expectedOutputPath) &&
                expectedOutputPath.EndsWith(".blend", StringComparison.OrdinalIgnoreCase) &&
                File.Exists(expectedOutputPath))
            {
                var live = BlenderStudioEngine.OpenInLiveBlender(expectedOutputPath);
                return live.Ok
                    ? new BlenderRunResult(true, live.Message, scriptPath, expectedOutputPath, glbPath)
                    : new BlenderRunResult(true, $"Built and verified {Path.GetFileName(expectedOutputPath)}. ({live.Message})", scriptPath, expectedOutputPath, glbPath);
            }

            if (!string.IsNullOrWhiteSpace(expectedOutputPath))
                return new BlenderRunResult(true, $"Rendered and verified {Path.GetFileName(expectedOutputPath)}.", scriptPath, expectedOutputPath, glbPath);

            return new BlenderRunResult(true, "Blender script executed successfully.", scriptPath, expectedOutputPath, glbPath);
        }
        catch (Exception ex)
        {
            return new BlenderRunResult(false, $"Blender error: {ex.Message}", scriptPath, expectedOutputPath, glbPath);
        }
    }

    public static async Task<(bool Ok, string Message)> InstallVerifiedPackageAsync(string packageId, CancellationToken ct)
    {
        if (!SafetyGuard.IsValidWingetPackageId(packageId))
            return (false, $"Refused invalid package ID '{packageId}'.");

        var psi = new ProcessStartInfo("winget", $"install --id {packageId.Trim()} --exact --accept-source-agreements --accept-package-agreements")
        {
            UseShellExecute = false,
            CreateNoWindow = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        try
        {
            using var proc = Process.Start(psi);
            if (proc is null) return (false, "Could not launch Windows Package Manager (winget).");
            await proc.WaitForExitAsync(ct);
            return proc.ExitCode == 0
                ? (true, $"Installed {packageId} via winget.")
                : (false, $"winget exited with code {proc.ExitCode}.");
        }
        catch (Exception ex)
        {
            return (false, $"Software install failed: {ex.Message}");
        }
    }

    public static string ExtractCinematicTitle(string prompt)
    {
        var raw = (prompt ?? "").Trim();
        var lower = raw.ToLowerInvariant();
        if (lower.Contains("ramayan") || raw.Contains("రామాయణ"))
            return "RAMAYANA";
        var m = Regex.Match(raw, "[\"“”']([^\"“”']{2,22})[\"“”']");
        if (m.Success) return m.Groups[1].Value.Trim().ToUpperInvariant();
        var cleaned = Regex.Replace(lower, @"\b(create|make|build|design|render|generate|blender|in|with|using|a|an|the|3d|cinematic|epic|gold|golden|title|logo|video|intro|animation|and|arrow|bow|model|scene)\b", " ");
        cleaned = Regex.Replace(cleaned, @"[^a-z0-9\s]", " ");
        cleaned = Regex.Replace(cleaned, @"\s+", " ").Trim().ToUpperInvariant();
        if (cleaned.Length is >= 2 and <= 18) return cleaned;
        return "NEXPILOT";
    }

    private static string EscapePythonRaw(string path) => path.Replace("\"", "\\\"").TrimEnd('\\');
}
