# Phase 2 LMS completion package

This package completes the API foundation for course content hierarchy, batch membership and course material metadata. Physical file transfer remains delegated to configured object storage; the API stores metadata and opaque storage keys only.

## Included API areas
- Course updates while Draft.
- Chapter CRUD and stable ordering within a course.
- Lesson CRUD, content type validation, publication flags and ordering.
- Batch membership management for institution Students and Teachers.
- Course material metadata registration and deletion.
- Role-scoped Owner/Admin/assigned-Teacher management and enrolled-Student read access.

## Security invariants
- All records are tenant-owned and tenant IDs are stamped from validated request context.
- Related chapter, lesson, course and batch IDs are checked within the active tenant.
- Student visibility requires a Published course and Active enrollment.
- Object storage keys are never returned to student-facing material listings; a separate signed-download service is required before exposing file downloads.

## Database
The entities and indexes already exist in the Phase 2 model. No destructive schema reset is permitted. Production schema changes must use reviewed EF Core migrations rather than EnsureCreated.

## Verification
The full integration suite must be run against the isolated `virtual_teacher_phase2_test` database after the complete implementation is pulled. A green build alone is not a substitute for integration tests.
