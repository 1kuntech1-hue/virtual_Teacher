# Virtual Teacher & Interviewer SaaS

Phased monorepo for the planned multi-tenant teaching, assessment and interview platform.

## Current phases
- Phase 0: Next.js chat shell, ASP.NET Core platform health API, FastAPI demo/Ollama boundary, Docker Compose dependencies and CI.
- Phase 1: ASP.NET Core Identity cookies, institution registration, tenant memberships, validated tenant selection, CSRF protection and tenant-isolation proof endpoints.

Still not implemented: complete LMS, syllabus editing/publishing UI, production migration lifecycle, email verification, password recovery, MFA, invitations, billing, full RAG, agents, OCR/vision, realtime voice, avatar generation, adapter training/serving or production deployment. Reserved folders are architecture boundaries, not finished features.

See [Platform API setup](apps/platform-api/README.md) and [implementation roadmap](docs/operations/implementation-roadmap.md). Do not store real student data or expose the development API publicly until production migrations, verification, audit logging, secrets management and security tests are complete.