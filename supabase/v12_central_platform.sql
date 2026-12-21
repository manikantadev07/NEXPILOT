-- NexPilot V12 — Centralized Online AI Platform Schema (PostgreSQL + Strict RLS)
-- Run AFTER schema.sql, quota_schema.sql, and v11_auth_history.sql in Supabase SQL Editor.

-- 1. Admin users table (strict backend-enforced permissions — never trust client flags!)
create table if not exists public.admin_users (
  user_id uuid primary key references auth.users(id) on delete cascade,
  created_at timestamptz not null default now()
);

alter table public.admin_users enable row level security;

create or replace function public.is_admin(p_uid uuid default auth.uid())
returns boolean
language sql
stable
security definer
set search_path = public
as $$
  select exists(select 1 from public.admin_users where user_id = p_uid);
$$;

drop policy if exists "Admins read admin_users" on public.admin_users;
create policy "Admins read admin_users"
  on public.admin_users for select
  using (public.is_admin());

-- 2. Singleton Platform Configuration (Admin changes provider/model/limits live — NO .exe rebuild needed!)
create table if not exists public.platform_config (
  id integer primary key check (id = 1),
  global_shutdown boolean not null default false,
  active_provider text not null default 'gemini' check (active_provider in ('gemini', 'groq', 'openrouter', 'openai', 'anthropic')),
  active_text_model text not null default 'gemini-helium',
  active_vision_model text not null default 'gemini-helium',
  active_live_model text not null default 'gemini-live-1',
  provider_enabled jsonb not null default '{"gemini":true,"groq":true,"openrouter":false,"openai":false,"anthropic":false}'::jsonb,
  default_daily_tasks integer not null default 10 check (default_daily_tasks >= 0),
  default_daily_vision integer not null default 20 check (default_daily_vision >= 0),
  default_daily_code integer not null default 5 check (default_daily_code >= 0),
  default_daily_voice integer not null default 15 check (default_daily_voice >= 0),
  default_daily_tokens integer not null default 50000 check (default_daily_tokens >= 0),
  global_daily_tasks integer not null default 500 check (global_daily_tasks >= 0),
  global_daily_vision integer not null default 1000 check (global_daily_vision >= 0),
  global_daily_code integer not null default 250 check (global_daily_code >= 0),
  max_concurrent_tasks integer not null default 2 check (max_concurrent_tasks >= 1),
  updated_at timestamptz not null default now()
);

insert into public.platform_config (id) values (1) on conflict (id) do nothing;

alter table public.platform_config enable row level security;

drop policy if exists "Admins manage platform_config" on public.platform_config;
create policy "Admins manage platform_config"
  on public.platform_config for all
  using (public.is_admin())
  with check (public.is_admin());

-- 3. Extend user_plans with multi-feature Free Tier limits & blocking
alter table public.user_plans add column if not exists is_blocked boolean not null default false;
alter table public.user_plans add column if not exists daily_vision_limit integer not null default 20;
alter table public.user_plans add column if not exists daily_code_limit integer not null default 5;
alter table public.user_plans add column if not exists daily_voice_limit integer not null default 15;
alter table public.user_plans add column if not exists daily_token_limit integer not null default 50000;
alter table public.user_plans add column if not exists used_vision_today integer not null default 0;
alter table public.user_plans add column if not exists used_code_today integer not null default 0;
alter table public.user_plans add column if not exists used_voice_today integer not null default 0;
alter table public.user_plans add column if not exists used_tokens_today integer not null default 0;
alter table public.user_plans add column if not exists active_tasks_count integer not null default 0;

drop policy if exists "Admins manage all user_plans" on public.user_plans;
create policy "Admins manage all user_plans"
  on public.user_plans for all
  using (public.is_admin())
  with check (public.is_admin());

-- 4. API Usage & Error Monitoring Logs (written strictly by Edge Functions using service_role)
create table if not exists public.api_usage_logs (
  id uuid primary key default gen_random_uuid(),
  user_id uuid references auth.users(id) on delete set null,
  feature text not null,
  provider text not null,
  model text not null,
  tokens_est integer not null default 0,
  latency_ms integer not null default 0,
  ok boolean not null default true,
  error_code text,
  created_at timestamptz not null default now()
);

create index if not exists idx_api_usage_logs_created on public.api_usage_logs (created_at desc);
create index if not exists idx_api_usage_logs_user on public.api_usage_logs (user_id, created_at desc);

alter table public.api_usage_logs enable row level security;

drop policy if exists "Admins read all usage logs" on public.api_usage_logs;
create policy "Admins read all usage logs"
  on public.api_usage_logs for select
  using (public.is_admin());

drop policy if exists "Users read own usage logs" on public.api_usage_logs;
create policy "Users read own usage logs"
  on public.api_usage_logs for select
  using (auth.uid() = user_id);

-- 5. Atomic Multi-Feature Quota Check & Consume RPC (server-only service_role)
create or replace function public.check_and_consume_quota(
  p_user_id uuid,
  p_feature text,
  p_tokens integer default 0
)
returns jsonb
language plpgsql
security definer
set search_path = public
as $$
declare
  v_cfg public.platform_config%rowtype;
  v_row public.user_plans%rowtype;
  v_global_used integer := 0;
  v_used integer := 0;
  v_limit integer := 0;
  v_global_limit integer := 0;
begin
  select * into v_cfg from public.platform_config where id = 1;
  if not found then
    insert into public.platform_config (id) values (1) returning * into v_cfg;
  end if;

  if v_cfg.global_shutdown then
    return jsonb_build_object('allowed', false, 'httpStatus', 503, 'reason', 'Cloud AI is temporarily paused by the administrator.');
  end if;

  insert into public.user_plans (
    user_id, plan, daily_limit, daily_vision_limit, daily_code_limit, daily_voice_limit, daily_token_limit, quota_date
  )
  values (
    p_user_id, 'free', v_cfg.default_daily_tasks, v_cfg.default_daily_vision,
    v_cfg.default_daily_code, v_cfg.default_daily_voice, v_cfg.default_daily_tokens, current_date
  )
  on conflict (user_id) do nothing;

  select * into v_row from public.user_plans where user_id = p_user_id for update;

  if v_row.is_blocked then
    return jsonb_build_object('allowed', false, 'httpStatus', 403, 'reason', 'Your account has been blocked by the administrator.');
  end if;

  -- Daily rollover reset
  if v_row.quota_date < current_date then
    update public.user_plans
    set used_today = 0,
        used_vision_today = 0,
        used_code_today = 0,
        used_voice_today = 0,
        used_tokens_today = 0,
        quota_date = current_date
    where user_id = p_user_id
    returning * into v_row;
  end if;

  -- Token ceiling check
  if (v_row.used_tokens_today + greatest(0, p_tokens)) > v_row.daily_token_limit then
    return jsonb_build_object('allowed', false, 'httpStatus', 429, 'reason', 'Daily token limit reached. Local desktop controls still work.');
  end if;

  -- Per-feature + global limits check
  if p_feature = 'vision' then
    v_used := v_row.used_vision_today;
    v_limit := v_row.daily_vision_limit;
    v_global_limit := v_cfg.global_daily_vision;
    select coalesce(sum(used_vision_today), 0) into v_global_used from public.user_plans where quota_date = current_date;
  elsif p_feature = 'code' then
    v_used := v_row.used_code_today;
    v_limit := v_row.daily_code_limit;
    v_global_limit := v_cfg.global_daily_code;
    select coalesce(sum(used_code_today), 0) into v_global_used from public.user_plans where quota_date = current_date;
  elsif p_feature = 'voice' then
    v_used := v_row.used_voice_today;
    v_limit := v_row.daily_voice_limit;
    v_global_limit := v_cfg.global_daily_tasks * 2;
    select coalesce(sum(used_voice_today), 0) into v_global_used from public.user_plans where quota_date = current_date;
  else
    v_used := v_row.used_today;
    v_limit := v_row.daily_limit;
    v_global_limit := v_cfg.global_daily_tasks;
    select coalesce(sum(used_today), 0) into v_global_used from public.user_plans where quota_date = current_date;
  end if;

  if v_used >= v_limit then
    return jsonb_build_object('allowed', false, 'httpStatus', 429, 'reason', 'Daily free AI limit reached for this feature. Local desktop controls still work.');
  end if;
  if v_global_used >= v_global_limit then
    return jsonb_build_object('allowed', false, 'httpStatus', 429, 'reason', 'Global daily free-tier quota reached. Please try again tomorrow.');
  end if;

  -- Increment usage atomically
  if p_feature = 'vision' then
    update public.user_plans set used_vision_today = used_vision_today + 1, used_tokens_today = used_tokens_today + greatest(0, p_tokens), updated_at = now()
    where user_id = p_user_id returning * into v_row;
    v_used := v_row.used_vision_today;
  elsif p_feature = 'code' then
    update public.user_plans set used_code_today = used_code_today + 1, used_tokens_today = used_tokens_today + greatest(0, p_tokens), updated_at = now()
    where user_id = p_user_id returning * into v_row;
    v_used := v_row.used_code_today;
  elsif p_feature = 'voice' then
    update public.user_plans set used_voice_today = used_voice_today + 1, used_tokens_today = used_tokens_today + greatest(0, p_tokens), updated_at = now()
    where user_id = p_user_id returning * into v_row;
    v_used := v_row.used_voice_today;
  else
    update public.user_plans set used_today = used_today + 1, used_tokens_today = used_tokens_today + greatest(0, p_tokens), updated_at = now()
    where user_id = p_user_id returning * into v_row;
    v_used := v_row.used_today;
  end if;

  return jsonb_build_object(
    'allowed', true,
    'plan', v_row.plan,
    'feature', p_feature,
    'used', v_used,
    'limit', v_limit,
    'remaining', greatest(0, v_limit - v_used),
    'activeProvider', v_cfg.active_provider,
    'activeTextModel', v_cfg.active_text_model,
    'activeVisionModel', v_cfg.active_vision_model,
    'activeLiveModel', v_cfg.active_live_model,
    'providerEnabled', v_cfg.provider_enabled
  );
end;
$$;

revoke all on function public.check_and_consume_quota(uuid, text, integer) from public;
revoke all on function public.check_and_consume_quota(uuid, text, integer) from anon;
revoke all on function public.check_and_consume_quota(uuid, text, integer) from authenticated;
grant execute on function public.check_and_consume_quota(uuid, text, integer) to service_role;

-- To promote your account as Admin after signing up:
-- insert into public.admin_users (user_id) values ('<YOUR-USER-UUID>') on conflict do nothing;
