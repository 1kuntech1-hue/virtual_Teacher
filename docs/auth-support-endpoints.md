# Password recovery and support configuration

## API routes

- `POST /api/v1/auth/forgot-password` — accepts `{ "email": "..." }`.
- `POST /api/v1/auth/reset-password` — accepts `{ "email": "...", "token": "...", "newPassword": "..." }`.
- `POST /api/v1/auth/register` — public institution-owner account creation; creates the first Owner membership.
- `POST /api/v1/tenant/members/accounts` — Owner/Admin creates a new Identity account and institution membership in one operation. Accepts `{ "email": "...", "displayName": "...", "password": "...", "role": "Teacher" }`; roles are constrained by the caller's institution role. Requires authentication, tenant header and CSRF token.
- `POST /api/v1/support/requests` — accepts `{ "name": "...", "email": "...", "subject": "...", "message": "..." }`.

All POST requests under `/api/v1` require the existing antiforgery cookie and `X-CSRF-TOKEN` request header. Fetch `GET /api/v1/auth/csrf` first and include credentials.

## SMTP settings

Password recovery delivery requires an SMTP server. Configure these values as environment variables or .NET user-secrets; never commit credentials:

- `Smtp__Host`
- `Smtp__Port` (defaults to 587)
- `Smtp__Username`
- `Smtp__Password`
- `Smtp__From`
- `Smtp__EnableSsl` (defaults to true)

The reset URL is built from `WebClient__Origin`. The API intentionally returns a generic response for existing and unknown email addresses.

Example local configuration (replace values with credentials from an SMTP provider):

```powershell
dotnet user-secrets set "Smtp:Host" "smtp.example.com" --project apps/platform-api/src/VirtualTeacher.Api/VirtualTeacher.Api.csproj
dotnet user-secrets set "Smtp:Port" "587" --project apps/platform-api/src/VirtualTeacher.Api/VirtualTeacher.Api.csproj
dotnet user-secrets set "Smtp:Username" "your-smtp-user" --project apps/platform-api/src/VirtualTeacher.Api/VirtualTeacher.Api.csproj
dotnet user-secrets set "Smtp:Password" "your-smtp-password" --project apps/platform-api/src/VirtualTeacher.Api/VirtualTeacher.Api.csproj
dotnet user-secrets set "Smtp:From" "no-reply@example.com" --project apps/platform-api/src/VirtualTeacher.Api/VirtualTeacher.Api.csproj
dotnet user-secrets set "WebClient:Origin" "http://localhost:3000" --project apps/platform-api/src/VirtualTeacher.Api/VirtualTeacher.Api.csproj
```

## Support-ticket schema

Development startup creates the additive `SupportTickets` table if it is missing. For an existing production database, review and apply `apps/platform-api/database/migrations/20261219_AddSupportTickets.sql` before deploying the API. This is an additive schema change; it does not drop or recreate existing tables.

## Frontend pages

- `/forgot-password`
- `/reset-password`
- `/support`
- `/about`
- `/features`
- `/courses`

The login panel colour is controlled in `apps/web/app/globals.css` by `--auth-panel-background`. Change its RGBA value; the final number controls opacity (0 is transparent, 1 is opaque).


## Local password-reset testing
When the API runs in the Development environment and SMTP is not configured, the forgot-password endpoint returns a one-time `developmentResetUrl` for an existing local account. The Forgot Password page displays this link so the reset flow can be tested without pretending an email was delivered. This token-returning development behaviour must never be enabled in a publicly accessible environment. In non-Development environments, configure SMTP before enabling password recovery.
