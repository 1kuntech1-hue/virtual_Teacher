# Platform API — Phase 1

Implements ASP.NET Core Identity cookie authentication, CSRF tokens, institution registration, tenant memberships, validated tenant selection and tenant-isolated sample resources.

## Provider compatibility
Uses Oracle's MySql.EntityFrameworkCore 10.0.12 for EF Core 10. Pomelo's released provider line targets EF Core 9 and must not be mixed with EF Core 10. Oracle's provider is GPL-2.0 with a Universal FOSS exception; review the current license terms for the intended commercial distribution before shipping.

## Local setup (PowerShell)
Start MySQL with `docker compose -f docker-compose.dev.yml up -d mysql`. The Compose host port is 3307 so it does not collide with an existing Windows MySQL on 3306.

```powershell
cd apps/platform-api/src/VirtualTeacher.Api
dotnet user-secrets init
dotnet user-secrets set "ConnectionStrings:DefaultConnection" "Server=127.0.0.1;Port=3307;Database=virtual_teacher;User=vt_app;Password=change-me-local-only;"
dotnet restore
dotnet build
dotnet run
```
The local credentials are only for Compose development. Use managed secrets and a least-privilege database account in production.

## API
1. GET `/api/v1/auth/csrf`; retain its cookies and send the returned requestToken as `X-CSRF-TOKEN` for every POST/PUT/PATCH/DELETE.
2. POST `/api/v1/auth/register` with email, password, displayName, tenantName and tenantSlug. This creates an institution Owner and signs in using an HttpOnly cookie.
3. GET `/api/v1/tenants` to list memberships.
4. Send the selected tenant UUID as `X-Tenant-Id` for tenant-scoped endpoints.
5. POST `/api/v1/auth/logout` with a fresh CSRF header.

## Not production complete
Email verification, password reset delivery, MFA, account recovery, invitations, tenant administration/role management, audit logging, reviewed EF migrations and the Next.js BFF cookie-forwarding UI remain outstanding. Development uses EnsureCreated only; production must not use EnsureCreated. Do not expose this API publicly or store real student data yet.