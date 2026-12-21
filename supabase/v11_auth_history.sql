-- NexPilot V11: Multi-User Private Task History & Strict Isolation (Supabase PostgreSQL)
-- Run AFTER schema.sql and quota_schema.sql in Supabase SQL Editor.

create table if not exists public.task_history (
  id uuid primary key default gen_random_uuid(),
  user_id uuid not null references auth.users(id) on delete cascade,
  goal text not null check (char_length(goal) between 1 and 600),
  outcome text not null check (char_length(outcome) <= 1000),
  succeeded boolean not null default false,
  step_count integer not null default 0 check (step_count >= 0),
  duration_ms bigint not null default 0 check (duration_ms >= 0),
  created_at timestamptz not null default now()
);

create index if not exists idx_task_history_user_created on public.task_history (user_id, created_at desc);

alter table public.task_history enable row level security;

drop policy if exists "Users read only own task history" on public.task_history;
create policy "Users read only own task history"
  on public.task_history for select
  using (auth.uid() = user_id);

drop policy if exists "Users insert only own task history" on public.task_history;
create policy "Users insert only own task history"
  on public.task_history for insert
  with check (auth.uid() = user_id);

drop policy if exists "Users delete only own task history" on public.task_history;
create policy "Users delete only own task history"
  on public.task_history for delete
  using (auth.uid() = user_id);
