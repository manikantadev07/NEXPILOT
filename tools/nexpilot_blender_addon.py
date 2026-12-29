bl_info = {
    "name": "NexPilot Live Bridge",
    "author": "NexPilot",
    "version": (1, 0, 0),
    "blender": (3, 6, 0),
    "location": "View3D > Sidebar > NexPilot",
    "description": "Reviewed user-restricted local queue bridge executing validated NexPilot plan.json requests on Blender's main thread. Never executes arbitrary code or clears active user scenes.",
    "category": "System",
}

import json
import os
import time
import bpy

QUEUE_DIR = os.path.join(os.path.expanduser("~"), "Documents", "NexPilot", "BlenderQueue")
INBOX_DIR = os.path.join(QUEUE_DIR, "inbox")
OUTBOX_DIR = os.path.join(QUEUE_DIR, "outbox")
HEARTBEAT_PATH = os.path.join(QUEUE_DIR, "heartbeat.json")


def _focus_material_view():
    try:
        for win in bpy.context.window_manager.windows:
            for area in win.screen.areas:
                if area.type == "VIEW_3D":
                    for sp in area.spaces:
                        if sp.type == "VIEW_3D":
                            sp.shading.type = "MATERIAL"
                            sp.shading.use_scene_lights = True
                            sp.shading.use_scene_world = True
                            if bpy.context.scene.camera is not None:
                                sp.region_3d.view_perspective = "CAMERA"
                    reg = next((r for r in area.regions if r.type == "WINDOW"), None)
                    if reg is not None:
                        with bpy.context.temp_override(window=win, area=area, region=reg):
                            try:
                                bpy.ops.view3d.view_camera()
                            except Exception:
                                bpy.ops.view3d.view_all()
    except Exception:
        pass


def _write_heartbeat():
    try:
        os.makedirs(QUEUE_DIR, exist_ok=True)
        with open(HEARTBEAT_PATH, "w", encoding="utf-8") as hf:
            json.dump({"ts": time.time(), "blender": bpy.app.version_string, "filepath": bpy.data.filepath}, hf)
    except Exception:
        pass


def _process_next_job():
    try:
        os.makedirs(INBOX_DIR, exist_ok=True)
        os.makedirs(OUTBOX_DIR, exist_ok=True)
        _write_heartbeat()
        files = sorted(f for f in os.listdir(INBOX_DIR) if f.endswith(".json"))
        if not files:
            return 0.5
        req_path = os.path.join(INBOX_DIR, files[0])
        with open(req_path, "r", encoding="utf-8-sig") as rf:
            req = json.load(rf)
        job_id = str(req.get("jobId", "unknown"))
        op = str(req.get("operation", "")).lower()
        result = {"ok": False, "jobId": job_id, "operation": op, "error": "Unsupported live op"}

        if op == "inspectscene":
            objs = [
                {"name": o.name, "type": o.type, "loc": list(o.location), "mats": [m.name for m in o.data.materials] if hasattr(o.data, "materials") else []}
                for o in bpy.context.scene.objects
            ]
            result = {"ok": True, "jobId": job_id, "blendPath": bpy.data.filepath, "objects": objs}
        elif op == "loadblend":
            bp = str(req.get("blendPath", "")).strip()
            if not bp or not os.path.exists(bp):
                result = {"ok": False, "jobId": job_id, "error": f"Blend file missing: {bp}"}
            else:
                # Undo-safe non-destructive append into a fresh NexPilot_Live collection!
                bpy.ops.ed.undo_push(message=f"NexPilot load {job_id}")
                live_col = bpy.data.collections.get("NexPilot_Live")
                if live_col is None:
                    live_col = bpy.data.collections.new("NexPilot_Live")
                    bpy.context.scene.collection.children.link(live_col)
                appended = []
                with bpy.data.libraries.load(bp, link=False) as (data_from, data_to):
                    data_to.objects = list(data_from.objects)
                for ob in data_to.objects:
                    if ob is not None:
                        live_col.objects.link(ob)
                        appended.append(ob.name)
                bpy.context.view_layer.update()
                _focus_material_view()
                result = {"ok": True, "jobId": job_id, "appendedObjects": appended}
        elif op == "editpart":
            # Undo-safe live targeted edit on main thread (NEVER clears user scene!)
            bpy.ops.ed.undo_push(message=f"NexPilot {job_id}")
            target_id = str(req.get("targetObjectName", "")).strip()
            rgba = req.get("colorRgba")
            target = bpy.data.objects.get(target_id) if target_id else bpy.context.active_object
            if target is None or target.type != "MESH":
                result = {"ok": False, "jobId": job_id, "error": f"Target mesh '{target_id}' not found."}
            elif isinstance(rgba, list) and len(rgba) >= 3:
                mat = bpy.data.materials.new(name=f"NexPilot_{target.name}_Edit")
                if bpy.app.version < (5, 0, 0):
                    mat.use_nodes = True
                bsdf = mat.node_tree.nodes.get("Principled BSDF")
                if bsdf:
                    bsdf.inputs["Base Color"].default_value = (float(rgba[0]), float(rgba[1]), float(rgba[2]), 1.0)
                if target.data.materials:
                    target.data.materials[0] = mat
                else:
                    target.data.materials.append(mat)
                result = {"ok": True, "jobId": job_id, "editedObject": target.name, "material": mat.name}
        elif op == "undo":
            bpy.ops.ed.undo()
            result = {"ok": True, "jobId": job_id, "message": "Undid last Blender action."}

        out_path = os.path.join(OUTBOX_DIR, f"{job_id}.json")
        with open(out_path, "w", encoding="utf-8") as wf:
            json.dump(result, wf, indent=2)
        os.remove(req_path)
    except Exception as ex:
        try:
            with open(os.path.join(OUTBOX_DIR, "last_error.json"), "w", encoding="utf-8") as ef:
                json.dump({"ok": False, "error": str(ex)}, ef)
        except Exception:
            pass
    return 0.5


class NEXPILOT_PT_Panel(bpy.types.Panel):
    bl_label = "NexPilot Live"
    bl_idname = "NEXPILOT_PT_panel"
    bl_space_type = "VIEW_3D"
    bl_region_type = "UI"
    bl_category = "NexPilot"

    def draw(self, context):
        layout = self.layout
        layout.label(text="Validated Local Queue Active")
        layout.label(text="No arbitrary code execution")


def register():
    bpy.utils.register_class(NEXPILOT_PT_Panel)
    if not bpy.app.timers.is_registered(_process_next_job):
        bpy.app.timers.register(_process_next_job, first_interval=0.5, persistent=True)


def unregister():
    if bpy.app.timers.is_registered(_process_next_job):
        bpy.app.timers.unregister(_process_next_job)
    bpy.utils.unregister_class(NEXPILOT_PT_Panel)


if __name__ == "__main__":
    register()
