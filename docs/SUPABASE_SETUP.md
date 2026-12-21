# NexPilot V11 — Supabase Setup Guide

NexPilot V11 uses **Supabase (PostgreSQL + Auth + strict Row Level Security)** for shared zero-AI workflows, opt-in public Q&A caching, per-user authentication, private task history, and optional server-side daily quota limits.

## 1. Create Project & Run SQL Migrations

1. Create a free project at [https://supabase.com](https://supabase.com).
2. Open **SQL Editor → New query** and run these three files **in order**:
   1. [`supabase/schema.sql`](../supabase/schema.sql) — `public.workflows` (5 starter workflows, public read / owner write), `public.knowledge_cache` (opt-in public Q&A cache), and `public.user_profiles` (`auth.uid() = user_id`).
   2. [`supabase/quota_schema.sql`](../supabase/quota_schema.sql) — `public.user_plans` (`free`: `25/day`, `pro`: `500/day`) + atomic `consume_user_quota` RPC (`service_role` only).
   3. [`supabase/v11_auth_history.sql`](../supabase/v11_auth_history.sql) — `public.task_history` (strict per-user RLS `auth.uid() = user_id` for select/insert/delete).

## 2. Connect NexPilot Desktop App

1. Go to **Supabase Dashboard → Project Settings → API**.
2. Copy:
   - **Project URL** (`https://<project-ref>.supabase.co`)
   - **`anon` / `publishable` key** *(NEVER put the `service_role` key inside `NexPilot.exe` or GitHub!)*
3. In **NexPilot → Right-click Orb → `Settings` → `Setup, Microphone, AI APIs & Gmail`**:
   - Paste Project URL & `anon` key → click **`Save Supabase`** → **`Test Supabase`**.
   - Under **User Account**, enter Email + Password → **`Sign Up`** or **`Sign In`**.
   - Sessions are stored securely in **Windows Credential Manager** (`NexPilot/SupabaseSession`).
   - Check **`Opt-in: save my private task history to my account`** only if you want multi-step goal summaries synced privately under your `user_id`.

## 3. Account Deletion & Multi-User Isolation

- Each user's `user_profiles`, `user_plans`, and `task_history` rows are strictly isolated by Postgres RLS (`auth.uid() = user_id`).
- NexPilot controls **only** its own local Windows PC — there is zero remote-control channel between users.
- Account deletion requires a server-side admin endpoint (calling `auth.admin.deleteUser(uid)` with `SUPABASE_SERVICE_ROLE_KEY`), so the privileged key is never shipped in the desktop client.
