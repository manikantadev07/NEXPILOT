-- NexPilot V13 — Unified Multi-Provider Cloud AI Gateway Schema (PostgreSQL + Strict RLS)
-- Run AFTER schema.sql, quota_schema.sql, v11_auth_history.sql, and v12_central_platform.sql.
-- NOTE: ZERO raw API keys are ever stored in any database table — secrets live strictly in Supabase Edge Function Secrets.

-- 1. Extend platform_config with FREE_ONLY_MODE & privacy controls
alter table public.platform_config add column if not exists free_only_mode boolean not null default true;
alter table public.platform_config add column if not exists allow_paid_fallback boolean not null default false;
alter table public.platform_config add column if not exists privacy_redaction_enabled boolean not null default true;

-- 2. AI Providers Metadata Registry (NO API keys stored here!)
create table if not exists public.ai_providers (
  id text primary key,
  display_name text not null,
  adapter_kind text not null check (adapter_kind in ('gemini', 'openai_compat', 'anthropic', 'cohere', 'cloudflare')),
  base_url text not null,
  env_secret_name text not null,
  enabled boolean not null default true,
  priority integer not null default 50,
  free_only_eligible boolean not null default false,
  supports_text boolean not null default true,
  supports_vision boolean not null default false,
  supports_tools boolean not null default false,
  supports_code boolean not null default true,
  supports_stt boolean not null default false,
  supports_tts boolean not null default false,
  rpm_limit integer not null default 30,
  rpd_limit integer not null default 1000,
  daily_token_limit integer not null default 200000,
  used_requests_today integer not null default 0,
  used_tokens_today integer not null default 0,
  quota_date date not null default current_date,
  health_status text not null default 'unknown' check (health_status in ('unknown', 'healthy', 'degraded', 'rate_limited', 'unconfigured', 'error')),
  last_error text,
  last_latency_ms integer,
  retry_after_utc timestamptz,
  last_checked_at timestamptz,
  terms_note text not null default 'Verify provider terms before public multi-user production pooling.',
  updated_at timestamptz not null default now()
);

alter table public.ai_providers enable row level security;

drop policy if exists "Admins manage ai_providers" on public.ai_providers;
create policy "Admins manage ai_providers"
  on public.ai_providers for all
  using (public.is_admin())
  with check (public.is_admin());

-- 3. AI Model Capabilities Catalog (admin-editable; no hardcoded stale model IDs in .exe!)
create table if not exists public.ai_models (
  id uuid primary key default gen_random_uuid(),
  provider_id text not null references public.ai_providers(id) on delete cascade,
  model_id text not null,
  display_name text not null,
  is_free_tier boolean not null default false,
  supports_text boolean not null default true,
  supports_vision boolean not null default false,
  supports_tools boolean not null default false,
  supports_code boolean not null default false,
  supports_audio_in boolean not null default false,
  supports_audio_out boolean not null default false,
  languages text[] not null default array['en','te','hi','ta','kn','ml'],
  context_window integer not null default 32768,
  latency_tier text not null default 'fast' check (latency_tier in ('ultra_fast', 'fast', 'balanced', 'reasoning')),
  priority integer not null default 50,
  enabled boolean not null default true,
  verified_at timestamptz,
  notes text,
  unique (provider_id, model_id)
);

alter table public.ai_models enable row level security;

drop policy if exists "Admins manage ai_models" on public.ai_models;
create policy "Admins manage ai_models"
  on public.ai_models for all
  using (public.is_admin())
  with check (public.is_admin());

-- 4. Private Per-User Tables (strict RLS: auth.uid() = user_id — never reused across accounts!)
create table if not exists public.user_preferences (
  user_id uuid primary key references auth.users(id) on delete cascade,
  preferred_language text not null default 'auto',
  voice_enabled boolean not null default true,
  screenshot_consent boolean not null default false,
  voice_consent boolean not null default false,
  document_consent boolean not null default false,
  updated_at timestamptz not null default now()
);

alter table public.user_preferences enable row level security;

drop policy if exists "Users manage own preferences" on public.user_preferences;
create policy "Users manage own preferences"
  on public.user_preferences for all
  using (auth.uid() = user_id)
  with check (auth.uid() = user_id);

create table if not exists public.task_sessions (
  id uuid primary key default gen_random_uuid(),
  user_id uuid not null references auth.users(id) on delete cascade,
  goal text not null check (char_length(goal) between 1 and 600),
  status text not null default 'running' check (status in ('running', 'completed', 'failed', 'cancelled', 'paused')),
  provider_used text,
  model_used text,
  steps_count integer not null default 0,
  tokens_est integer not null default 0,
  created_at timestamptz not null default now(),
  completed_at timestamptz
);

create index if not exists idx_task_sessions_user on public.task_sessions (user_id, created_at desc);

alter table public.task_sessions enable row level security;

drop policy if exists "Users manage own task_sessions" on public.task_sessions;
create policy "Users manage own task_sessions"
  on public.task_sessions for all
  using (auth.uid() = user_id)
  with check (auth.uid() = user_id);

create table if not exists public.conversation_messages (
  id uuid primary key default gen_random_uuid(),
  user_id uuid not null references auth.users(id) on delete cascade,
  session_id uuid references public.task_sessions(id) on delete cascade,
  role text not null check (role in ('user', 'assistant', 'tool')),
  content text not null check (char_length(content) <= 8000),
  language text,
  created_at timestamptz not null default now()
);

create index if not exists idx_conv_messages_user on public.conversation_messages (user_id, created_at desc);

alter table public.conversation_messages enable row level security;

drop policy if exists "Users manage own conversation_messages" on public.conversation_messages;
create policy "Users manage own conversation_messages"
  on public.conversation_messages for all
  using (auth.uid() = user_id)
  with check (auth.uid() = user_id);

-- 5. Seed All 11 Supported Cloud AI Providers (no secrets stored; secret names only!)
insert into public.ai_providers (
  id, display_name, adapter_kind, base_url, env_secret_name, enabled, priority,
  free_only_eligible, supports_vision, supports_tools, supports_code, supports_stt, supports_tts,
  rpm_limit, rpd_limit, terms_note
)
values
  ('gemini',     'Google Gemini',          'gemini',        'https://generativelanguage.googleapis.com/v1beta', 'GEMINI_API_KEY',        true,  10, true,  true,  true,  true,  true,  true,  15, 1000, 'Google AI Studio free tier has RPM/RPD caps; verify redistribution terms.'),
  ('groq',       'Groq',                   'openai_compat', 'https://api.groq.com/openai/v1',                   'GROQ_API_KEY',          true,  20, true,  false, true,  true,  true,  false, 30, 1000, 'Groq free tier supports fast inference & Whisper STT; verify multi-user terms.'),
  ('openrouter', 'OpenRouter',             'openai_compat', 'https://openrouter.ai/api/v1',                       'OPENROUTER_API_KEY',    true,  30, true,  true,  true,  true,  false, false, 20, 200,  'Only models tagged `:free` are eligible in FREE_ONLY_MODE.'),
  ('cloudflare', 'Cloudflare Workers AI',  'cloudflare',    'https://api.cloudflare.com/client/v4/accounts',    'CLOUDFLARE_API_TOKEN',  false, 40, true,  false, false, true,  true,  false, 50, 1000, 'Requires CLOUDFLARE_ACCOUNT_ID + CLOUDFLARE_API_TOKEN secrets.'),
  ('mistral',    'Mistral AI',             'openai_compat', 'https://api.mistral.ai/v1',                          'MISTRAL_API_KEY',       false, 50, true,  false, true,  true,  false, false, 15, 500,  'Experiment tier subject to rate limits & data-usage terms.'),
  ('nvidia',     'NVIDIA NIM',             'openai_compat', 'https://integrate.api.nvidia.com/v1',                'NVIDIA_API_KEY',        false, 60, true,  true,  true,  true,  false, false, 20, 500,  'Trial credits expire; check current catalog availability.'),
  ('sambanova',  'SambaNova',              'openai_compat', 'https://api.sambanova.ai/v1',                        'SAMBANOVA_API_KEY',     false, 70, true,  false, false, true,  false, false, 20, 500,  'Fast free developer tier where eligible.'),
  ('cohere',     'Cohere',                 'cohere',        'https://api.cohere.com/v2',                          'COHERE_API_KEY',        false, 80, true,  false, true,  true,  false, false, 20, 1000, 'Trial key is non-commercial evaluation only.'),
  ('huggingface','Hugging Face Router',    'openai_compat', 'https://router.huggingface.co/v1',                   'HF_API_TOKEN',          false, 90, true,  false, false, true,  true,  false, 15, 300,  'Free monthly inference quota; check model licenses.'),
  ('openai',     'OpenAI',                 'openai_compat', 'https://api.openai.com/v1',                          'OPENAI_API_KEY',        false, 100, false, true, true,  true,  true,  true,  60, 5000, 'Paid provider — blocked when FREE_ONLY_MODE is enabled.'),
  ('anthropic',  'Anthropic Claude',       'anthropic',     'https://api.anthropic.com/v1',                       'ANTHROPIC_API_KEY',     false, 110, false, true, true,  true,  false, false, 60, 5000, 'Paid provider — blocked when FREE_ONLY_MODE is enabled.')
on conflict (id) do nothing;

-- Seed initial capability records (admin should verify/refresh via Admin Dashboard -> Discover Models)
insert into public.ai_models (provider_id, model_id, display_name, is_free_tier, supports_vision, supports_tools, supports_code, supports_audio_in, supports_audio_out, latency_tier, priority, notes)
values
  ('gemini',     'gemini-helium',            'Gemini Helium (Primary Multimodal)', true,  true,  true,  true,  true,  true,  'fast',       10, 'Supports text, vision, JSON tools, and Live Voice.'),
  ('groq',       'llama-3.3-70b-versatile',  'Llama 3.3 70B (Groq)',               true,  false, true,  true,  false, false, 'ultra_fast', 20, 'Fast free-tier reasoning & planning fallback.'),
  ('openrouter', 'meta-llama/llama-3.3-70b-instruct:free', 'Llama 3.3 70B Free (OR)', true, false, false, true, false, false, 'balanced', 30, 'Free-tier OpenRouter model (check live catalog).'),
  ('mistral',    'mistral-small-latest',     'Mistral Small Latest',               true,  false, true,  true,  false, false, 'fast',       50, 'Verify against /v1/models.'),
  ('cloudflare', '@cf/meta/llama-3.1-8b-instruct', 'Llama 3.1 8B (CF Workers AI)', true, false, false, true, false, false, 'fast',     40, 'Uses Cloudflare daily neuron free allowance.'),
  ('cohere',     'command-r',                'Cohere Command R',                   true,  false, true,  false, false, false, 'balanced',   80, 'Evaluation trial tier only.'),
  ('openai',     'gpt-4o-mini',              'GPT-4o mini (Paid)',                 false, true,  true,  true,  false, false, 'fast',       100, 'Blocked in FREE_ONLY_MODE.'),
  ('anthropic',  'claude-3-5-haiku-latest',  'Claude 3.5 Haiku (Paid)',            false, true,  true,  true,  false, false, 'fast',       110, 'Blocked in FREE_ONLY_MODE.')
on conflict (provider_id, model_id) do nothing;

-- 6. Atomic Provider Quota & Health Updater RPC (service_role only)
create or replace function public.record_provider_usage(
  p_provider_id text,
  p_tokens integer,
  p_ok boolean,
  p_latency_ms integer,
  p_error text default null,
  p_retry_after_sec integer default 0
)
returns void
language plpgsql
security definer
set search_path = public
as $$
begin
  update public.ai_providers
  set used_requests_today = case when quota_date < current_date then 1 else used_requests_today + 1 end,
      used_tokens_today = case when quota_date < current_date then greatest(0, p_tokens) else used_tokens_today + greatest(0, p_tokens) end,
      quota_date = current_date,
      last_latency_ms = p_latency_ms,
      last_checked_at = now(),
      health_status = case
        when p_ok then 'healthy'
        when p_retry_after_sec > 0 then 'rate_limited'
        else 'degraded'
      end,
      last_error = case when p_ok then null else left(coalesce(p_error, 'error'), 300) end,
      retry_after_utc = case when p_retry_after_sec > 0 then now() + make_interval(secs => p_retry_after_sec) else null end,
      updated_at = now()
  where id = p_provider_id;
end;
$$;

revoke all on function public.record_provider_usage(text, integer, boolean, integer, text, integer) from public;
revoke all on function public.record_provider_usage(text, integer, boolean, integer, text, integer) from anon;
revoke all on function public.record_provider_usage(text, integer, boolean, integer, text, integer) from authenticated;
grant execute on function public.record_provider_usage(text, integer, boolean, integer, text, integer) to service_role;
