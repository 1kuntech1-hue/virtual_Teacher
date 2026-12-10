# Adapter lifecycle

Use one governed base model per compatible serving pool. Train task adapters (Python, mathematics, interviewer style) from reviewed datasets using LoRA/QLoRA. Adapters are off by default; a validated router activates one only when task, model compatibility, entitlement and evaluation status permit it. Registry records base/adapter revision, dataset provenance, license, config and metrics. Use bounded workers, queue limits, GPU memory budgets, eviction and fallback. Use RAG—not fine-tuning—for changing factual course knowledge.
