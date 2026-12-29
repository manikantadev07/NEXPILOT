-- NexPilot V15 Cloud Blender Knowledge & Training Dataset Schema (Supabase Postgres + Strict RLS)
-- Keeps laptop storage tiny: tutorial steps, tags, full-text RAG search, and QLoRA JSONL rows live in Postgres!
-- Paste into: Supabase Dashboard -> SQL Editor -> New query -> Run

create table if not exists public.blender_knowledge (
  id uuid primary key default gen_random_uuid(),
  slug text unique not null,
  source_title text not null check (char_length(source_title) between 2 and 200),
  source_url text,
  source_kind text not null default 'curated_seed'
    check (source_kind in ('curated_seed', 'youtube_captions', 'local_srt', 'local_text', 'local_media_whisper')),
  timestamp_range text,
  instruction text not null check (char_length(instruction) between 5 and 800),
  input_context text not null default '',
  recipe_text text not null check (char_length(recipe_text) between 10 and 4000),
  tags text[] not null default '{}',
  language text not null default 'en',
  is_public boolean not null default true,
  owner_id uuid references auth.users(id) on delete cascade,
  tsv tsvector generated always as (
    to_tsvector('simple', coalesce(source_title, '') || ' ' || coalesce(instruction, '') || ' ' || coalesce(recipe_text, ''))
  ) stored,
  created_at timestamptz not null default now(),
  updated_at timestamptz not null default now()
);

-- Fast indexes (GIN for tags & full-text search, btree for owner RLS lookup)
create index if not exists idx_blender_knowledge_tsv on public.blender_knowledge using gin (tsv);
create index if not exists idx_blender_knowledge_tags on public.blender_knowledge using gin (tags);
create index if not exists idx_blender_knowledge_owner on public.blender_knowledge (owner_id) where owner_id is not null;

alter table public.blender_knowledge enable row level security;

-- Public curated/shared recipes are readable by all NexPilot clients (0 laptop storage!).
-- Private user-imported tutorials are readable ONLY by their owner via cached (select auth.uid()).
drop policy if exists "Read public or own blender knowledge" on public.blender_knowledge;
create policy "Read public or own blender knowledge"
  on public.blender_knowledge for select
  using (is_public = true or owner_id = (select auth.uid()));

-- Authenticated users can insert ONLY their own private rows (never forge public rows or another user's owner_id)
drop policy if exists "Users insert own blender knowledge" on public.blender_knowledge;
create policy "Users insert own blender knowledge"
  on public.blender_knowledge for insert
  to authenticated
  with check (owner_id = (select auth.uid()) and is_public = false);

drop policy if exists "Users update own blender knowledge" on public.blender_knowledge;
create policy "Users update own blender knowledge"
  on public.blender_knowledge for update
  to authenticated
  using (owner_id = (select auth.uid()))
  with check (owner_id = (select auth.uid()) and is_public = false);

drop policy if exists "Users delete own blender knowledge" on public.blender_knowledge;
create policy "Users delete own blender knowledge"
  on public.blender_knowledge for delete
  to authenticated
  using (owner_id = (select auth.uid()));

-- Seed core advanced Blender 5.x tool-use recipes (idempotent)
insert into public.blender_knowledge (slug, source_title, source_kind, instruction, input_context, recipe_text, tags, language, is_public)
values
  (
    'core-wooden-stool-bevel-pbr',
    'NexPilot Core: Parametric Wooden Furniture',
    'curated_seed',
    'Create a realistic beveled wooden chair or 3-leg stool in Blender 5.x with wood grain PBR shading.',
    'Cylinder, Cone, Bevel modifier, Principled BSDF, Noise+Mapping+Bump, Area Lights, AgX',
    'Create round seat via primitive_cylinder_add(vertices=48) in exact meters, apply scale, add BEVEL (width=0.008m, segments=3) + shade_smooth. Add recessed apron cylinder beneath seat. Build 3-4 splayed tapered legs via primitive_cone_add aligned from top anchor ring to z=0 using Vector.to_track_quat(''Z'',''Y'').to_euler(). Connect legs with stretcher braces at 34% height. Build oak wood Principled BSDF via TexCoord(Object)->Mapping(1.5,14,1.5)->Noise(Scale=16,Detail=6)->Bump(0.22)->Normal. Scale 3-point Area lights proportionally and enable AgX.',
    array['bevel','wood','material','lighting','furniture','export'],
    'en',
    true
  ),
  (
    'core-sculpt-voronoi-creature',
    'NexPilot Core: Organic Sculpt & Armor Subsurf',
    'curated_seed',
    'Build a sculpted organic creature head or armor piece using Subdivision Surface, Mirror, and Voronoi scales.',
    'Bmesh loft, Subsurf, Mirror, Voronoi Texture, Bump, Metallic Clearcoat',
    'Construct bilateral topology with Mirror modifier (use_axis=(True,False,False), use_clip=True) and recalc_face_normals. Stack SUBSURF (levels=1, render_levels=2). Drive scale/engraving micro-relief with ShaderNodeTexVoronoi(Scale=28)->Bump(0.18)->Normal. Separate eyes, horns, jaw, and plates as tagged child objects for targeted voice edits.',
    array['subsurf','mirror','sculpt','material','lighting'],
    'en',
    true
  ),
  (
    'core-arch-boolean-array-solidify',
    'NexPilot Core: Architectural Boolean & Array Bays',
    'curated_seed',
    'Design an architectural facade or sci-fi corridor cleanly using Solidify, Boolean Exact, Array, and Bevel.',
    'Box, Solidify, Boolean Difference, Array, Bevel, Thin Alpha Glass',
    'Model one modular bay with SOLIDIFY(0.18m). Cut window openings via BOOLEAN(DIFFERENCE, EXACT) with hidden cutter, then BEVEL(segments=2). Repeat with ARRAY(FIXED_COUNT). Use thin low-alpha glass (Alpha=0.16, Roughness=0.08) so interior lamps stay sharp in EEVEE without noisy refraction.',
    array['solidify','boolean','array','bevel','glass','architecture','lighting'],
    'en',
    true
  ),
  (
    'core-armature-walk-cycle',
    'NexPilot Core: Rigged Armature Walk Cycle',
    'curated_seed',
    'Rig and animate a humanoid or mechanical knight walk cycle in Blender.',
    'Armature, EditBones, PoseMode keyframes, Cyclic F-Curves',
    'Build Root->Pelvis->Spine->Chest->Neck->Head plus L/R Thigh/Shin/Foot and UpperArm/Forearm/Hand bones. Parent rigid armor segments directly to bones to avoid skinning distortion. Keyframe 4 walk poses (Contact, Down, Passing, Up) over 24-32 frames with opposite arm-leg swing and loop cleanly keeping feet grounded at z=0.',
    array['rigging','animation','armature','character'],
    'en',
    true
  ),
  (
    'core-indic-rain-mirror-title',
    'NexPilot Core: Cinema Indic 3D Title Reveal',
    'curated_seed',
    'Create a cinema-grade Telugu/Hindi/English 3D movie title reveal with rain glass reflections.',
    'DirectWrite SVG curve import, Curve Extrude/Bevel, Camera Dolly, Rain streaks, AgX',
    'Pre-shape Indic conjuncts (Telugu/Hindi) via Windows DirectWrite into closed SVG paths before importing via bpy.ops.import_curve.svg. Center bounds, face -Y, extrude=0.008, bevel=0.0008. Honor ALL negative rules (no gold, no arrow). Hide area lights from glossy mirror reflection (visible_glossy=False). Animate camera dolly + rain streaks for exact duration*fps frames, mux yuv420p H.264 MP4 via FFmpeg.',
    array['title','glass','animation','camera','lighting','render'],
    'en',
    true
  ),
  (
    'core-blender5-vse-multishot',
    'NexPilot Core: Multi-Shot Cinema VSE (Blender 5.x)',
    'curated_seed',
    'Assemble a multi-shot animated cinema sequence in Blender 5.x Video Sequence Editor.',
    'scene.sequence_editor.strips, Image/Movie/Sound strips, blend_alpha fade',
    'Keep each shot as an independent .blend with consistent hero palettes. On Blender 5.x ALWAYS use seq.strips (fallback seq.sequences only on older versions). Channel 1 video/image sequences, Channel 2 dialogue/narration, Channel 3 SFX, Channel 4 ducked music. Keyframe blend_alpha fade-out at end and save non-destructive _vse.blend.',
    array['vse','animation','cinema','render'],
    'en',
    true
  ),
  (
    'core-geometry-nodes-scatter',
    'NexPilot Core: Geometry Nodes Procedural Scatter',
    'curated_seed',
    'Build a non-destructive Geometry Nodes scatter/instancing setup for trees, rocks, or city blocks.',
    'GeometryNodeModifier, Poisson Disk Distribute, Instance on Points, Random Value',
    'Attach NODES modifier to terrain. Feed into GeometryNodeDistributePointsOnFaces (Poisson Disk avoids overlap) -> GeometryNodeInstanceOnPoints with seed-locked FunctionNodeRandomValue for Z rotation and 0.82-1.18 scale jitter. Combine with GeometryNodeJoinGeometry keeping modifier live inside .blend.',
    array['geometry_nodes','modifier','architecture'],
    'en',
    true
  ),
  (
    'core-cinema-3point-agx',
    'NexPilot Core: Cinema 3-Point Lighting & AgX Framing',
    'curated_seed',
    'Set up dramatic cinema 3-point lighting, focal length choice, and AgX view transform in EEVEE.',
    'Camera focal length, aim_at quaternion, Area Lights, AgX',
    'Use 24-35mm for sweeping architecture, 50mm for realistic furniture/products, 85mm for dramatic close-ups. Aim camera with to_track_quat(''-Z'',''Y''). Place warm Key 45 deg off-camera, cool Fill opposite at 35-45% energy, crisp Rim behind subject at 70-85% energy. Disable visible_glossy on mirror-facing area lights. Enable AgX.',
    array['lighting','camera','render','cinema'],
    'en',
    true
  )
on conflict (slug) do nothing;
