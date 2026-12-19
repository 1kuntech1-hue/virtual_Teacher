# Phase 2 — LMS foundation

## Goal
Deliver the institution-scoped learning management foundation used by Owner/Admin, assigned Teachers and enrolled Students. This phase creates the core course and learning-delivery domain; it does not yet implement AI teaching, live classrooms, assessments, payments or avatar generation.

## Domain
- **Course**: tenant-owned course with Draft, Published or Archived lifecycle.
- **CourseTeacher**: assignment of an institution Teacher to a course.
- **Chapter**: ordered section within a course.
- **Lesson**: ordered learning unit within a chapter, with Text, Video, Document or Mixed content type.
- **Batch**: institution cohort with Planned, Active, Completed or Archived lifecycle.
- **BatchMembership**: teacher/student membership in a batch.
- **CourseEnrollment**: student's enrollment in a course, optionally associated with a batch.
- **CourseMaterial**: metadata for a file attached to a course, chapter or lesson. Binary storage is handled separately; do not store file bytes in MySQL.

All identifiers are GUIDs. Every LMS record carries TenantId. TenantId is derived from the validated ITenantContext, never trusted from request bodies. Tenant-scoped relationships and authorization must prevent cross-institution references.

## Authorization
- Owner/Admin: manage institution courses, teachers, chapters, lessons, batches, memberships, enrollments and materials.
- Teacher: read assigned courses; manage chapters, lessons and materials only for courses assigned to them.
- Student: read published courses and lessons for active enrollments; no write access.
- Reviewer and platform roles: no LMS access by default.

## API delivery sequence
1. Course list/create/update/publish/archive and teacher assignment.
2. Chapter and lesson management with ordering.
3. Batch management and batch membership.
4. Course enrollment and student "my courses".
5. Course material metadata and storage integration.

All endpoints live under /api/v1/tenant and require authentication plus validated tenant context. Mutations require role checks and server-side validation.

## Data and migration safety
The current development setup uses EnsureCreated. Do not generate and apply a first migration blindly against an existing database. First inspect the real virtual_teacher and virtual_teacher_test schemas, compare them with the EF model, and agree a baseline strategy. Never drop or recreate user databases without explicit approval. Validate both an existing-schema upgrade and a clean database path before changing startup behavior.

## Implementation sequence
- Milestone 1: domain entities and EF model configuration (no schema migration applied).
- Milestone 2: tenant-safe course APIs and authorization tests.
- Milestone 3: chapters, lessons and batches.
- Milestone 4: enrollments and materials.
- Milestone 5: institution, teacher and student UI workspaces.

## Acceptance criteria
- Every LMS row is scoped to a tenant.
- Request payloads cannot choose TenantId.
- Cross-tenant course, chapter, lesson, batch, enrollment and material access is denied or returns not found.
- Teachers can modify only assigned courses.
- Students can only read published enrolled learning content.
- Automated tests cover role permissions, tenant isolation, validation and persistence.
- Existing Phase 1 auth/tenant regression tests remain passing.
