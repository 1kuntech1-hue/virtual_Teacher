# Virtual Teacher & Interviewer SaaS

Phased monorepo for the planned multi-tenant teaching, assessment and interview platform.

## Phase 0 implemented
- Next.js 16 web chat shell.
- ASP.NET Core 10 platform health/info API.
- FastAPI AI API with deterministic demo mode and optional Ollama local inference.
- Docker Compose development dependencies: MySQL, Redis, Qdrant, MinIO and optional Ollama.
- Python API tests and GitHub Actions CI.

**Not yet implemented:** production identity, tenant authorization, billing, LMS, full RAG, LangGraph agents, OCR/vision, realtime voice, avatar generation, adapter training/serving or production deployment. Reserved folders are architecture boundaries, not finished features.

## Repository map
- apps/web — Next.js frontend.
- apps/platform-api — ASP.NET Core business API.
- services/ai-api — FastAPI boundary.
- services/ai-core — agents, pedagogy, memory, guardrails, workflows.
- services/model-serving — base model and on-demand adapter lifecycle.
- services/rag — ingestion, OCR, embeddings, retrieval, reranking, citations.
- services/multimodal — parallel OCR + vision pipeline.
- services/realtime — STT, VAD, TTS, interruption and turn management.
- services/avatar — consent, preparation and synchronization.
- services/workers — background jobs.
- ml — Colab notebooks, datasets, training and evaluation.
- infra — local infrastructure; contracts — shared API/events.

## Prerequisites
Git, Node.js 20.9+ (Node 22 recommended), Python 3.12, .NET 10 SDK and Docker Desktop with Compose. Ollama optional.

## Start (PowerShell)
Infrastructure:
```powershell
docker compose -f docker-compose.dev.yml up -d mysql redis qdrant minio
```
AI API:
```powershell
cd services/ai-api
py -3.12 -m venv .venv
.\.venv\Scripts\Activate.ps1
python -m pip install --upgrade pip
pip install -e ".[dev]"
Copy-Item .env.example .env
python -m pytest -q
uvicorn app.main:app --reload --host 127.0.0.1 --port 8000
```
Platform API (new terminal):
```powershell
cd apps/platform-api/src/VirtualTeacher.Api
dotnet restore
dotnet run --urls http://127.0.0.1:8080
```
Web (new terminal):
```powershell
cd apps/web
Copy-Item .env.example .env.local
npm install
npm run dev
```
Open http://localhost:3000.

Optional Ollama: start compose with `--profile llm`, then `ollama pull qwen3:4b`. Benchmark against available RAM/VRAM.

## Checks
- AI: `cd services/ai-api; python -m pytest -q`
- Web: `cd apps/web; npm run lint; npm run build`
- Platform: `cd apps/platform-api/src/VirtualTeacher.Api; dotnet build`

## Rules
Use feature branches/PRs. Implement tenant authorization before storing user data. Agents use least-privilege allowlisted tools. AI syllabi remain drafts until teacher approval; students see published versions read-only. OCR and vision may run concurrently but require confidence-aware reconciliation. Adapters are off by default. Avatar likeness/voice requires documented consent. Never commit secrets, private student data or model weights.

See docs/operations/implementation-roadmap.md.
