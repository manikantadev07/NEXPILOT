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

    public static string ProjectsRoot => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        "NexPilot",
        "BlenderProjects");

    public static string? FindBlenderExecutable()
    {
        var candidates = new List<string>();
        foreach (var pf in new[]
                 {
                     Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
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

    public static string? ExtractAndFinalizeBlenderScript(string? rawResponse, string blendPath, string glbPath, string? renderPreviewPath = null)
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

        string kind =
            p.Contains("ramayan") || p.Contains("రామాయణ") || p.Contains("title") || p.Contains("టైటిల్") || p.Contains("logo") || p.Contains("లోగో") || p.Contains("arrow") || p.Contains("బాణం") || p.Contains("bow") || p.Contains("ధనుస్") ? "cinematic_title" :
            p.Contains("car") || p.Contains("vehicle") || p.Contains("కారు") || p.Contains("కార్") ? "car" :
            p.Contains("house") || p.Contains("home") || p.Contains("villa") || p.Contains("ఇల్లు") ? "house" :
            p.Contains("city") || p.Contains("building") || p.Contains("tower") || p.Contains("నగరం") ? "city" :
            p.Contains("tree") || p.Contains("forest") || p.Contains("nature") || p.Contains("చెట్టు") ? "tree" :
            p.Contains("robot") || p.Contains("human") || p.Contains("character") || p.Contains("person") || p.Contains("హ్యూమన్") || p.Contains("రోబో") ? "humanoid" :
            p.Contains("rocket") || p.Contains("spaceship") || p.Contains("రాకెట్") ? "rocket" :
            p.Contains("game") || p.Contains("level") || p.Contains("platform") || p.Contains("island") || p.Contains("గేమ్") ? "game_level" :
            p.Contains("room") || p.Contains("table") || p.Contains("chair") || p.Contains("furniture") ? "room" :
            "showcase";

        var sb = new StringBuilder();
        sb.AppendLine("import bpy");
        sb.AppendLine("import math");
        sb.AppendLine();
        sb.AppendLine("# NexPilot V14 Safe Procedural Scene Builder");
        sb.AppendLine("bpy.ops.wm.read_factory_settings(use_empty=True)");
        sb.AppendLine();
        sb.AppendLine("""
            def make_mat(name, rgba, metallic=0.0, roughness=0.45, emission=None):
                mat = bpy.data.materials.new(name=name)
                mat.use_nodes = True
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

            def assign(obj, mat):
                if obj.data.materials:
                    obj.data.materials[0] = mat
                else:
                    obj.data.materials.append(mat)

            def add_box(name, loc, scale, mat, bevel=0.0):
                bpy.ops.mesh.primitive_cube_add(location=(0.0, 0.0, 0.0))
                obj = bpy.context.active_object
                obj.name = name
                obj.scale = scale
                bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
                obj.location = loc
                if bevel > 0.0:
                    mod = obj.modifiers.new(name="Bevel", type='BEVEL')
                    mod.width = bevel
                    mod.segments = 2
                assign(obj, mat)
                return obj

            def smooth_obj(obj):
                try:
                    bpy.ops.object.select_all(action='DESELECT')
                    obj.select_set(True)
                    bpy.context.view_layer.objects.active = obj
                    bpy.ops.object.shade_smooth()
                except Exception:
                    pass

            def add_cyl(name, loc, radius, depth, mat, rot=(0.0, 0.0, 0.0), verts=24):
                bpy.ops.mesh.primitive_cylinder_add(vertices=verts, radius=radius, depth=depth, location=loc, rotation=rot)
                obj = bpy.context.active_object
                obj.name = name
                smooth_obj(obj)
                assign(obj, mat)
                return obj

            def add_sphere(name, loc, radius, mat, segs=24):
                bpy.ops.mesh.primitive_uv_sphere_add(segments=segs, ring_count=16, radius=radius, location=loc)
                obj = bpy.context.active_object
                obj.name = name
                smooth_obj(obj)
                assign(obj, mat)
                return obj

            def add_cone(name, loc, r1, r2, depth, mat, verts=24):
                bpy.ops.mesh.primitive_cone_add(vertices=verts, radius1=r1, radius2=r2, depth=depth, location=loc)
                obj = bpy.context.active_object
                obj.name = name
                smooth_obj(obj)
                assign(obj, mat)
                return obj

            def setup_studio(cam_loc=(8.0, -9.0, 6.0), target=(0.0, 0.0, 1.0)):
                scene = bpy.context.scene
                if scene.world is None:
                    scene.world = bpy.data.worlds.new("StudioWorld")
                scene.world.use_nodes = True
                bg = scene.world.node_tree.nodes.get("Background")
                if bg:
                    bg.inputs[0].default_value = (0.04, 0.055, 0.09, 1.0)
                    bg.inputs[1].default_value = 0.85
                bpy.ops.object.light_add(type='SUN', location=(6.0, -6.0, 12.0), rotation=(0.7, 0.2, 0.5))
                sun = bpy.context.active_object
                sun.data.energy = 3.6
                bpy.ops.object.light_add(type='AREA', location=(-6.0, -4.0, 6.0), rotation=(1.0, 0.0, -0.8))
                fill = bpy.context.active_object
                fill.data.energy = 180.0
                bpy.ops.object.camera_add(location=cam_loc)
                cam = bpy.context.active_object
                direction = (target[0] - cam_loc[0], target[1] - cam_loc[1], target[2] - cam_loc[2])
                import mathutils
                cam.rotation_euler = mathutils.Vector(direction).to_track_quat('-Z', 'Y').to_euler()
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
                    scene.world.use_nodes = True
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
                    add_box("Pedestal", (0, 0, 0.1), (2.2, 2.2, 0.1), make_mat("PedestalMat", (0.2, 0.22, 0.26, 1), roughness=0.5))
                    armor = make_mat("Armor", (0.14, 0.56, 0.96, 1), metallic=0.5, roughness=0.28)
                    joint = make_mat("Joint", (0.16, 0.18, 0.22, 1), metallic=0.7, roughness=0.35)
                    eye = make_mat("Eyes", (0.2, 0.95, 1.0, 1), emission=(0.2, 0.95, 1.0, 1))
                    add_box("Torso", (0, 0, 1.55), (0.48, 0.28, 0.55), armor)
                    add_box("Waist", (0, 0, 0.98), (0.34, 0.22, 0.12), joint)
                    add_cyl("Neck", (0, 0, 2.18), 0.12, 0.2, joint)
                    add_sphere("Head", (0, 0, 2.52), 0.32, armor)
                    for ex in (-0.11, 0.11):
                        add_sphere(f"Eye_{ex}", (ex, -0.27, 2.56), 0.06, eye, segs=14)
                    for side in (-1, 1):
                        add_cyl(f"UpperArm_{side}", (side * 0.68, 0, 1.72), 0.11, 0.55, armor)
                        add_sphere(f"Shoulder_{side}", (side * 0.62, 0, 1.98), 0.15, joint)
                        add_cyl(f"Forearm_{side}", (side * 0.68, 0, 1.15), 0.095, 0.52, joint)
                        add_cyl(f"Thigh_{side}", (side * 0.24, 0, 0.66), 0.14, 0.55, armor)
                        add_cyl(f"Shin_{side}", (side * 0.24, 0, 0.25), 0.115, 0.42, joint)
                        add_box(f"Foot_{side}", (side * 0.24, -0.09, 0.08), (0.13, 0.24, 0.08), armor)
                    setup_studio((4.8, -5.8, 2.8), (0.0, 0.0, 1.45))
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
            sb.AppendLine("bpy.context.scene.render.resolution_x = 960");
            sb.AppendLine("bpy.context.scene.render.resolution_y = 540");
            sb.AppendLine($"bpy.context.scene.render.filepath = r\"{EscapePythonRaw(renderPreviewPath)}\"");
            sb.AppendLine("bpy.ops.render.render(write_still=True)");
        }

        return (sb.ToString(), kind, blendPath, glbPath);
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

        var args = background
            ? $"--background --python \"{scriptPath}\""
            : $"--python \"{scriptPath}\"";

        try
        {
            var psi = new ProcessStartInfo(blenderExe, args)
            {
                UseShellExecute = false,
                CreateNoWindow = background,
                RedirectStandardOutput = background,
                RedirectStandardError = background
            };
            using var proc = Process.Start(psi);
            if (proc is null)
                return new BlenderRunResult(false, "Could not start Blender.", scriptPath, expectedOutputPath, glbPath);

            if (!background)
                return new BlenderRunResult(true, "Opened Blender and built your 3D scene.", scriptPath, expectedOutputPath, glbPath);

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromMinutes(3));
            var errTask = proc.StandardError.ReadToEndAsync(timeoutCts.Token);
            var outTask = proc.StandardOutput.ReadToEndAsync(timeoutCts.Token);
            await proc.WaitForExitAsync(timeoutCts.Token);
            var errText = await errTask;
            _ = await outTask;

            if (proc.ExitCode != 0)
                return new BlenderRunResult(false, $"Blender exited with code {proc.ExitCode}.", scriptPath, expectedOutputPath, glbPath, errText);

            if (!string.IsNullOrWhiteSpace(expectedOutputPath))
            {
                if (File.Exists(expectedOutputPath) && new FileInfo(expectedOutputPath).Length > 0)
                    return new BlenderRunResult(true, $"Rendered and verified {Path.GetFileName(expectedOutputPath)}.", scriptPath, expectedOutputPath, glbPath);
                return new BlenderRunResult(false, "Blender finished, but the expected output file was not created.", scriptPath, expectedOutputPath, glbPath, errText);
            }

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
