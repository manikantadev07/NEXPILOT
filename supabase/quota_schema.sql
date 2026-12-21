-- NexPilot Central Managed Quota & Plans Schema (Supabase PostgreSQL)
-- Paste into: Supabase Dashboard -> SQL Editor -> New query -> Run
-- Gives Free users a safe daily AI request limit; Pro users get higher limits.
-- ONLY the Vercel backend (using SUPABASE_SERVICE_ROLE_KEY) can increment usage or upgrade plans.

create table if not exists public.user_plans (
  user_id uuid primary key references auth.users(id) on delete cascade,
  plan text not null default 'free' check (plan in ('free', 'pro')),
  daily_limit integer not null default 25 check (daily_limit >= 0),
  used_today integer not null default 0 check (used_today >= 0),
  quota_date date not null default current_date,
  updated_at timestamptz not null default now()
);

alter table public.user_plans enable row level security;

-- Users can view ONLY their own quota/plan (cannot edit daily_limit or plan!)
drop policy if exists "Users read own plan" on public.user_plans;
create policy "Users read own plan"
  on public.user_plans for select
  using (auth.uid() = user_id);

-- Atomic quota consumption function (call ONLY from server with service_role key!)
create or replace function public.consume_user_quota(p_user_id uuid)
returns jsonb
language plpgsql
security definer
set search_path = public
as $$
declare
  v_row public.user_plans%rowtype;
begin
  insert into public.user_plans (user_id, plan, daily_limit, used_today, quota_date)
  values (p_user_id, 'free', 25, 0, current_date)
  on conflict (user_id) do nothing;

  select * into v_row
  from public.user_plans
  where user_id = p_user_id
  for update;

  if v_row.quota_date < current_date then
    v_row.used_today := 0;
    v_row.quota_date := current_date;
  end if;

  if v_row.used_today >= v_row.daily_limit then
    return jsonb_build_object(
      'allowed', false,
      'plan', v_row.plan,
      'usedToday', v_row.used_today,
      'dailyLimit', v_row.daily_limit,
      'remaining', 0
    );
  end if;

  update public.user_plans
  set used_today = v_row.used_today + 1,
      quota_date = v_row.quota_date,
      updated_at = now()
  where user_id = p_user_id
  returning * into v_row;

  return jsonb_build_object(
    'allowed', true,
    'plan', v_row.plan,
    'usedToday', v_row.used_today,
    'dailyLimit', v_row.daily_limit,
    'remaining', greatest(0, v_row.daily_limit - v_row.used_today)
  );
end;
$$;

-- Restrict RPC execution strictly to service_role (never callable by anonymous/end-user clients!)
revoke all on function public.consume_user_quota(uuid) from public;
revoke all on function public.consume_user_quota(uuid) from anon;
revoke all on function public.consume_user_quota(uuid) from authenticated;
grant execute on function public.consume_user_quota(uuid) to service_role;

-- Example: upgrade a paying user to Pro (run manually or from your payment webhook):
-- update public.user_plans set plan = 'pro', daily_limit = 500 where user_id = '<USER_UUID>';
