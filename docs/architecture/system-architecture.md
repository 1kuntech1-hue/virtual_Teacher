# System architecture

Browser (Next.js) -> ASP.NET Core Platform API -> MySQL business records, identity and tenancy.
Platform API (authenticated internal calls) -> FastAPI AI API -> AI Core, model serving, RAG, multimodal, realtime and avatar services.
Redis: queues/cache. Qdrant: vector retrieval with mandatory tenant filters. S3-compatible storage: documents, images and approved avatar assets.

Current code exposes only health and demo chat endpoints. Authentication, internal service authentication, database access and tenant isolation are not implemented. Do not expose development services publicly.

## Image question pipeline
1. Validate upload and permissions; preprocess orientation, resize, denoise and crop.
2. Start OCR and vision branches concurrently when both are useful.
3. OCR extracts text, ordering, boxes and confidence.
4. Vision describes diagrams, charts, layout and visual relationships.
5. Merge reconciles labels/regions; low-confidence conflict triggers retry, crop or clarification.
6. Course RAG can run concurrently when context is known.
7. Primary reasoning model receives question, OCR, vision and retrieved sources.
8. Pedagogy workflow explains at the learner's level and asks a formative check.

Parallel execution does not mean all models must stay resident on one GPU. A resource-aware scheduler may queue or serialize work when VRAM is constrained.
