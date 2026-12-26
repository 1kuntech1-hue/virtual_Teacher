# Virtual Teacher AI inference on Google Colab

This is an **optional development setup** for computers that cannot run local LLMs.

## What stays local

Keep the existing application architecture:
- Next.js frontend
- ASP.NET Core platform API
- MySQL (and other infrastructure services you actually need)
- Python AI API

Only the Ollama inference server runs in the Colab runtime. The Python AI API continues using its existing Ollama-compatible `/api/tags` and `/api/chat` requests. No course-generation prompts, schemas, endpoints, or local inference implementation need to be rewritten.

## Start Colab

1. Open `virtual_teacher_colab.ipynb` in Google Colab.
2. Select a GPU runtime if one is available (Runtime -> Change runtime type -> T4 GPU, if offered).
3. Run the notebook cells in order.
4. The final cell prints a temporary HTTPS `trycloudflare.com` URL. Keep the Colab tab/session running.

The notebook installs Ollama, pulls `gemma3:4b` by default, and exposes the Ollama HTTP API through a temporary Cloudflare quick tunnel.

## Point the local AI API to Colab

In `services/ai-api/.env` on your computer, set:

```env
OLLAMA_BASE_URL=https://YOUR-COLAB-TUNNEL.trycloudflare.com
OLLAMA_MODEL=gemma3:4b
OLLAMA_ENABLED=true
REQUEST_TIMEOUT_SECONDS=600
```

Replace the URL with the exact URL printed by the notebook. Do not add `/api` to the end. Restart the Python AI API after changing the file.

The existing AI API model-discovery endpoint (`GET /api/v1/models`) should then list the models installed in the Colab Ollama runtime. Select a model that is actually listed. To use another model, pull it in the Colab notebook/runtime and refresh the model list.

## Switch back to local inference later

Change only the local AI API environment settings:

```env
OLLAMA_BASE_URL=http://127.0.0.1:11434
OLLAMA_MODEL=gemma3:4b
OLLAMA_ENABLED=true
```

Restart the Python AI API. No source-code change is required.

## Important limitations and security

- Colab is a temporary development runtime, not production hosting. It can disconnect, reset, impose usage limits, or become unavailable. When it stops, inference stops.
- The quick tunnel URL changes when you recreate the tunnel.
- A Cloudflare quick tunnel is publicly reachable and this notebook does not add authentication to the Ollama endpoint. Treat the URL as a temporary secret, do not share it, and do not send confidential student data, credentials, private documents, or sensitive personal information through this development tunnel.
- Do not use this public quick-tunnel setup for production. Before production, put inference behind authenticated access (for example, a private network or an authenticated gateway), add rate limits, and use an appropriate hosted GPU service.
- The local AI API, frontend, and platform API still consume RAM. Start only the services needed for the current task. Colab moves the model workload; it does not move the database or the rest of the application.
- Google Colab free GPU availability and session duration are not guaranteed.

## Troubleshooting

- If the tunnel URL does not appear, rerun the tunnel cell after confirming Ollama is responding on port 11434.
- If the local AI API reports a timeout, increase `REQUEST_TIMEOUT_SECONDS`, shorten the source notes, or choose a smaller model available in Colab.
- If `/api/v1/models` fails, test the printed tunnel URL plus `/api/tags` in a browser. Keep the trailing `/api/tags` only for this browser test; the `OLLAMA_BASE_URL` setting itself must be the base URL.
- If Colab disconnects, rerun the notebook and update `OLLAMA_BASE_URL` with the new tunnel URL.


## InfiniteTalk avatar video worker

The active avatar renderer is **InfiniteTalk**. It runs as a separate Colab worker and does not change the Ollama inference route.

1. Open [infinitetalk_avatar_colab.ipynb](./infinitetalk_avatar_colab.ipynb) in Colab.
2. The notebook creates an isolated Python 3.10 environment for the renderer, so it does not depend on the Python version used by the Colab notebook kernel. It also installs the matching PyTorch/CUDA packages and worker dependencies there.
3. Select a GPU runtime. Run the preflight cell before installing or downloading anything.
4. The official Wan 2.1 I2V 14B base checkpoint is about 82 GB. The InfiniteTalk single-person checkpoint is about 10 GB and the INT8 quantized checkpoint is about 19.5 GB. This notebook checks for approximately 145 GB of free disk before downloads.
5. The notebook enables INT8 quantization, T5 CPU offload and low-VRAM parameter offload. These reduce memory pressure but do not guarantee that a 15–16 GB T4 GPU can render successfully. A larger GPU is strongly preferred.
6. The notebook starts an authenticated FastAPI worker and a temporary Cloudflare quick tunnel. Copy the exact URL and random token it prints.
7. Add these values to services/ai-api/.env on your computer and restart the AI API:

```env
INFINITETALK_WORKER_BASE_URL=https://YOUR-INFINITETALK-TUNNEL.trycloudflare.com
INFINITETALK_WORKER_TOKEN=YOUR_RANDOM_WORKER_TOKEN
```

8. In Teacher Studio → Virtual Teacher, choose InfiniteTalk, prepare and review the teaching plan, ensure likeness consent is active, upload a teacher portrait and speech audio, then generate a preview.

The first worker accepts image + audio and generates a 480p or 720p MP4. It limits the first preview to 120 seconds of audio. TTS is not connected yet, and generated previews are not published automatically. The upstream audio encoder is Chinese Wav2Vec2; Hindi and English performance must be benchmarked before production.

LongCat Avatar 1.6 remains a future option. Its notebook and worker source are retained in the repository, but its hardware preflight is not compatible with a typical Colab T4 and it is not currently selectable as a connected renderer. MuseTalk, LatentSync and the other listed engines are also not connected.

The temporary Cloudflare tunnel is for development only. Keep the random bearer token secret, use only media with explicit likeness/voice rights, and do not expose this worker publicly for production. Colab sessions can disconnect and quick-tunnel URLs change.
