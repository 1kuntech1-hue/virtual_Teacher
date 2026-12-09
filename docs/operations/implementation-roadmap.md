# Implementation roadmap

0. Foundation: monorepo, local infrastructure, web-to-AI demo chat, platform health endpoints, Python tests and CI.
1. Identity/tenancy: ASP.NET Identity, roles, tenant membership, authorization policies, MySQL migrations and audit events. Tenant isolation before user data.
2. LMS/pedagogy: courses, enrollments, syllabus draft generation, teacher editing/approval/publishing, immutable versions, student read-only view, lesson checkpoints/resume.
3. AI/RAG: model providers, Ollama, LangGraph supervisor and bounded agents, prompt registry, document ingestion, embeddings, Qdrant tenant filters, reranking, citations and memory.
4. Multimodal: secure image upload, preprocessing, parallel OCR/vision, confidence-aware merge, RAG context and primary reasoning.
5. Assessments/interviews: question banks, rubrics, interviewer, mastery evidence, isolated coding sandbox, scoreboard and teacher review.
6. Voice/avatar: STT, VAD, interruption/barge-in, TTS, session resume, consent-gated avatar preparation and synchronization.
7. Adapters: governed datasets, LoRA/QLoRA, adapter registry, evaluation, on-demand loading, memory limits and rollback.
8. SaaS operations: subscriptions, entitlements, quotas, metering, signed payment webhooks, invoices, observability, backups, security/load tests and deployment.

Release gates: no real user data before auth/tenant tests; no unrestricted agent tools; no avatar without documented authorization; no student access to draft syllabus or other tenant data; no adapter promotion without evaluation and license review; no production launch based only on unit tests.
