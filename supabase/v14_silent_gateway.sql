-- NexPilot V14 — Silent Seamless Failover & Extra Provider Model Catalog
-- Run AFTER v13_unified_gateway.sql. Zero raw API keys are ever stored in SQL tables.

-- Enable Hugging Face Router (token must be set in Edge Function Secrets as HF_API_TOKEN)
update public.ai_providers
set enabled = true,
    updated_at = now()
where id in ('huggingface', 'mistral', 'nvidia', 'sambanova', 'cloudflare');

-- Add default model catalog rows for Hugging Face, NVIDIA NIM, and SambaNova
-- (Verify exact live model IDs in Admin Dashboard -> Discover Models if a provider updates its catalog.)
insert into public.ai_models (provider_id, model_id, display_name, is_free_tier, supports_text, supports_vision, supports_tools, supports_code, latency_tier, priority, notes)
values
  ('huggingface', 'meta-llama/Llama-3.3-70B-Instruct', 'Llama 3.3 70B (HF Router)', true, true, false, false, true, 'fast', 90, 'Use Fine-grained token with Inference Providers permission only.'),
  ('nvidia',      'meta/llama-3.3-70b-instruct',       'Llama 3.3 70B (NVIDIA NIM)', true, true, false, true, true, 'fast', 60, 'Verify against integrate.api.nvidia.com/v1/models.'),
  ('sambanova',   'Meta-Llama-3.3-70B-Instruct',       'Llama 3.3 70B (SambaNova)', true, true, false, false, true, 'ultra_fast', 70, 'Fast free developer tier where available.')
on conflict (provider_id, model_id) do nothing;
