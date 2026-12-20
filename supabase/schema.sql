-- NexPilot Shared Database Schema for Supabase (PostgreSQL + Strict RLS)
-- Paste into: Supabase Dashboard -> SQL Editor -> New query -> Run

-- 1. Shared Workflows / Macros Library (0 AI API calls to execute!)
create table if not exists public.workflows (
  id uuid primary key default gen_random_uuid(),
  slug text unique not null,
  title text not null,
  app_name text not null default 'Any',
  triggers text[] not null default '{}',
  steps jsonb not null default '[]'::jsonb,
  is_public boolean not null default true,
  created_by uuid references auth.users(id) on delete set null,
  created_at timestamptz not null default now(),
  updated_at timestamptz not null default now()
);

alter table public.workflows enable row level security;

-- Everyone (including NexPilot desktop app with anon key) can read ONLY public workflows
drop policy if exists "Public workflows are readable" on public.workflows;
create policy "Public workflows are readable"
  on public.workflows for select
  using (is_public = true);

-- Only authenticated owners can insert/update/delete their own workflows
drop policy if exists "Authenticated users manage own workflows" on public.workflows;
create policy "Authenticated users manage own workflows"
  on public.workflows for all
  using (auth.uid() = created_by)
  with check (auth.uid() = created_by);

-- 2. Opt-in Public Knowledge Base / Q&A Cache (reduces AI API quota usage!)
-- NOTE: NEVER store private browser history, cookies, passwords, emails, or personal data here.
create table if not exists public.knowledge_cache (
  id uuid primary key default gen_random_uuid(),
  question_norm text unique not null,
  question text not null check (char_length(question) between 2 and 400),
  answer text not null check (char_length(answer) between 1 and 2000),
  language text not null default 'en',
  source_url text,
  created_by uuid references auth.users(id) on delete set null,
  updated_at timestamptz not null default now()
);

create index if not exists idx_knowledge_cache_norm on public.knowledge_cache (question_norm);

alter table public.knowledge_cache enable row level security;

-- Everyone can read cached public Q&A entries
drop policy if exists "Public knowledge cache is readable" on public.knowledge_cache;
create policy "Public knowledge cache is readable"
  on public.knowledge_cache for select
  using (true);

-- Authenticated users can add/update public Q&A cache entries safely
drop policy if exists "Authenticated users write knowledge cache" on public.knowledge_cache;
create policy "Authenticated users write knowledge cache"
  on public.knowledge_cache for insert
  with check (auth.role() = 'authenticated' and char_length(question) <= 400 and char_length(answer) <= 2000);

-- 3. Private Per-User Sync (Settings, Personal Macros, Address Book)
create table if not exists public.user_profiles (
  user_id uuid primary key references auth.users(id) on delete cascade,
  settings jsonb not null default '{}'::jsonb,
  private_macros jsonb not null default '[]'::jsonb,
  updated_at timestamptz not null default now()
);

alter table public.user_profiles enable row level security;

drop policy if exists "Users access only own profile" on public.user_profiles;
create policy "Users access only own profile"
  on public.user_profiles for all
  using (auth.uid() = user_id)
  with check (auth.uid() = user_id);

-- 4. Starter Shared Workflows (idempotent seed data)
insert into public.workflows (slug, title, app_name, triggers, steps, is_public)
values
  (
    'open-canva-design',
    'Open Canva Home',
    'Canva',
    array['start canva design', 'canva design open cheyi', 'కాన్వా డిజైన్ ఓపెన్ చేయి'],
    '[{"type":"open_site","url":"https://www.canva.com"}]'::jsonb,
    true
  ),
  (
    'open-photopea-editor',
    'Open Photopea Photo Editor',
    'Photopea',
    array['start photo editor', 'open free photoshop', 'ఫ్రీ ఫోటోషాప్ ఓపెన్ చేయి'],
    '[{"type":"open_site","url":"https://www.photopea.com"}]'::jsonb,
    true
  ),
  (
    'youtube-telugu-songs',
    'Search Telugu Songs on YouTube',
    'YouTube',
    array['play telugu music', 'telugu songs youtube', 'తెలుగు పాటలు పెట్టు'],
    '[{"type":"search_youtube","text":"telugu songs"}]'::jsonb,
    true
  ),
  (
    'new-browser-tab',
    'Open New Browser Tab',
    'Browser',
    array['new tab', 'open new tab', 'కొత్త ట్యాబ్ ఓపెన్ చేయి', 'కొత్త ట్యాబ్'],
    '[{"type":"press_key","target":"ctrl+t"}]'::jsonb,
    true
  ),
  (
    'reopen-closed-tab',
    'Reopen Closed Browser Tab',
    'Browser',
    array['reopen tab', 'restore closed tab', 'మూసిన ట్యాబ్ ఓపెన్ చేయి'],
    '[{"type":"press_key","target":"ctrl+shift+t"}]'::jsonb,
    true
  )
on conflict (slug) do nothing;
