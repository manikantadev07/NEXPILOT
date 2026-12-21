# NexPilot V12 — Centralized Online AI Platform Setup Guide

NexPilot V12 operates as a **centralized, online, multi-user AI platform** powered by **Supabase** (Auth + PostgreSQL + Edge Functions + Secrets + RLS) — **no user API keys, no local LLM models, and no extra backend server required**.

## 1. Run SQL Migrations in Supabase (In Order)

Open **Supabase Dashboard → SQL Editor → New query** and run:
1. [`supabase/schema.sql`](../supabase/schema.sql) — `workflows`, `knowledge_cache`, `user_profiles`
2. [`supabase/quota_schema.sql`](../supabase/quota_schema.sql) — `user_plans`
3. [`supabase/v11_auth_history.sql`](../supabase/v11_auth_history.sql) — private `task_history`
4. [`supabase/v12_central_platform.sql`](../supabase/v12_central_platform.sql) — `admin_users`, `is_admin()`, `platform_config`, `api_usage_logs`, and atomic `check_and_consume_quota` RPC

## 2. Promote Your Admin Account

1. Sign up once with your email inside NexPilot (or **Supabase Auth → Users**).
2. Copy your **User UUID** from Supabase Auth → Users.
3. Run in SQL Editor:
   ```sql
   insert into public.admin_users (user_id) values ('<YOUR-USER-UUID>') on conflict do nothing;
   ```

## 3. Add Provider Secrets & Deploy Edge Functions

In **Supabase Dashboard → Edge Functions → Secrets** (or via CLI `npx supabase secrets set`):
- `GEMINI_API_KEY` *(required for Gemini text, vision, Blender scripts, and Live Voice ephemeral tokens)*
- `GROQ_API_KEY` *(optional — free-tier fallback for text/planning)*
- `OPENROUTER_API_KEY` *(optional fallback)*
- `OPENAI_API_KEY` *(optional fallback)*
- `ANTHROPIC_API_KEY` *(optional fallback)*
- `TAVILY_API_KEY` / `BRAVE_API_KEY` *(optional — live web search grounding)*

Deploy both Edge Functions:
```powershell
npx supabase login
npx supabase link --project-ref <YOUR-PROJECT-REF>
npx supabase functions deploy ai-brain
npx supabase functions deploy admin-api
```

## 4. Open the Admin Dashboard

Open [`admin-dashboard/index.html`](../admin-dashboard/index.html) (or host it statically on Vercel/GitHub Pages/Supabase Storage):
- Sign in with your Admin email & password.
- Monitor total/active users, daily usage, recent errors.
- Toggle **Emergency Shutdown**, switch providers/models **live without updating `NexPilot.exe`**, adjust Free/Pro daily limits, and block/unblock users.

## 5. Free-Tier Limits & Cost Safety

Default initial limits enforced **server-side** (cannot be bypassed by clients):
- Local desktop controls (apps, mouse, keyboard, tabs, volume, brightness, OCR): **Unlimited**
- Cloud AI Tasks: **10 / user / day** (`500` global/day)
- Cloud Vision Requests: **20 / user / day** (`1,000` global/day)
- Code / Blender Script Generation: **5 / user / day** (`250` global/day)
- Live Voice Sessions: **15 / user / day**
- Paid billing is **never** enabled automatically. When quotas are exhausted, cloud AI pauses cleanly while local desktop controls keep working.

> **Important Provider Terms Note:** Free tiers from Gemini, Groq, OpenRouter, etc. enforce strict RPM/RPD caps and their terms of service may restrict high-volume commercial multi-user pooling or require paid tiers for production redistribution. Always verify each provider's current Terms of Service before scaling publicly.
