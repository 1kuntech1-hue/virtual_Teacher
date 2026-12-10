# Phase 1 — Authentication and tenant isolation

ApplicationUser is a global identity. Tenant is an institution. TenantMembership assigns a tenant-scoped role (Owner, Admin, Teacher, Student), allowing the same user to hold different roles across institutions. TenantResource is a sample entity for isolation tests.

The browser's X-Tenant-Id is only a requested tenant, not proof of access. The authenticated user is resolved from the Identity cookie; the API checks that user's TenantMembership before populating the scoped tenant context. EF query filters use only this validated context, and inserts are stamped from it rather than trusting a client TenantId.

Do not call IgnoreQueryFilters in normal handlers. Future raw SQL, workers, caches, vector retrieval, object storage, realtime sessions and agent tools must all carry an explicitly validated tenant scope. Membership lookup is deliberately outside tenant query filtering because it establishes authorization. Cookie-authenticated unsafe requests require antiforgery validation.