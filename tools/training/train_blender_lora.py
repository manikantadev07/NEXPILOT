r"""
NexPilot Blender QLoRA Fine-Tuning Script (Qwen3-4B / 1.7B / 8B)
----------------------------------------------------------------
Run this script on a CUDA GPU machine (e.g., RTX 12GB+ VRAM or free Google Colab T4 GPU)
using the `blender_training.jsonl` dataset exported from NexPilot's Tutorial Knowledge Base.

Install (on GPU machine / Colab):
  pip install "unsloth[colab-new] @ git+https://github.com/unslothai/unsloth.git"
  pip install --no-deps trl peft accelerate bitsandbytes

Run:
  python train_blender_lora.py --data blender_training.jsonl --model unsloth/Qwen3-4B-bnb-4bit --out ./nexpilot_blender_lora

Then drop the exported `.gguf` into:
  %LOCALAPPDATA%\NexPilot\OfflineModels\
(or import into Ollama via `ollama create nexpilot-blender -f Modelfile`).
"""

import argparse
import json
from pathlib import Path


def load_jsonl(path: Path):
    rows = []
    with path.open("r", encoding="utf-8") as f:
        for line in f:
            line = line.strip()
            if not line:
                continue
            obj = json.loads(line)
            if "instruction" in obj and "output" in obj:
                rows.append(obj)
    return rows


def main():
    parser = argparse.ArgumentParser(description="Fine-tune Qwen3 for NexPilot Blender automation")
    parser.add_argument("--data", required=True, help="Path to blender_training.jsonl exported by NexPilot")
    parser.add_argument("--model", default="unsloth/Qwen3-4B-bnb-4bit", help="Base HuggingFace model ID")
    parser.add_argument("--out", default="./nexpilot_blender_out", help="Output directory for LoRA & GGUF")
    parser.add_argument("--epochs", type=int, default=3, help="Training epochs")
    parser.add_argument("--max-seq-len", type=int, default=2048)
    args = parser.parse_args()

    data_path = Path(args.data)
    rows = load_jsonl(data_path)
    if not rows:
        raise SystemExit(f"No valid instruction/output records found in {data_path}")
    print(f"Loaded {len(rows)} training examples from {data_path}")

    # Lazy import so syntax/dry-run validation works without GPU libraries installed
    from datasets import Dataset
    from trl import SFTTrainer
    from transformers import TrainingArguments
    from unsloth import FastLanguageModel

    model, tokenizer = FastLanguageModel.from_pretrained(
        model_name=args.model,
        max_seq_length=args.max_seq_len,
        load_in_4bit=True,
    )
    model = FastLanguageModel.get_peft_model(
        model,
        r=16,
        target_modules=["q_proj", "k_proj", "v_proj", "o_proj", "gate_proj", "up_proj", "down_proj"],
        lora_alpha=16,
        lora_dropout=0.0,
        bias="none",
        use_gradient_checkpointing="unsloth",
    )

    def format_row(example):
        text = (
            "<|im_start|>system\n"
            "You are NexPilot's Blender 5.x modeling & video editing assistant. "
            "Produce accurate, safe, parametric steps using verified Blender modifiers and Principled BSDF materials.<|im_end|>\n"
            f"<|im_start|>user\n{example['instruction']}\n{example.get('input', '')}<|im_end|>\n"
            f"<|im_start|>assistant\n{example['output']}<|im_end|>"
        )
        return {"text": text}

    ds = Dataset.from_list([format_row(r) for r in rows])

    out_dir = Path(args.out)
    out_dir.mkdir(parents=True, exist_ok=True)

    trainer = SFTTrainer(
        model=model,
        tokenizer=tokenizer,
        train_dataset=ds,
        dataset_text_field="text",
        max_seq_length=args.max_seq_len,
        args=TrainingArguments(
            per_device_train_batch_size=2,
            gradient_accumulation_steps=4,
            warmup_steps=10,
            num_train_epochs=args.epochs,
            learning_rate=2e-4,
            fp16=True,
            logging_steps=10,
            output_dir=str(out_dir / "checkpoints"),
            optim="adamw_8bit",
            save_strategy="epoch",
        ),
    )

    trainer.train()

    lora_dir = out_dir / "lora_adapter"
    model.save_pretrained(str(lora_dir))
    tokenizer.save_pretrained(str(lora_dir))
    print(f"Saved LoRA adapter to {lora_dir}")

    # Export quantized Q4_K_M GGUF ready to drop straight back into NexPilot OfflineModels!
    gguf_dir = out_dir / "gguf"
    model.save_pretrained_gguf(str(gguf_dir), tokenizer, quantization_method="q4_k_m")
    print(f"Exported GGUF to {gguf_dir}. Copy the .gguf into %LOCALAPPDATA%\\NexPilot\\OfflineModels\\")

    modelfile = gguf_dir / "Modelfile"
    modelfile.write_text(
        "FROM ./unsloth.Q4_K_M.gguf\n"
        "PARAMETER temperature 0.15\n"
        "SYSTEM You are NexPilot's custom-trained offline Blender assistant.\n",
        encoding="utf-8",
    )
    print(f"Wrote Ollama Modelfile to {modelfile}")


if __name__ == "__main__":
    main()
