# Blog.Gateway

A reverse proxy (YARP) sitting in front of `Blog.API` and
`blog-notifications` — the single entry point `blog-blazor` talks to in
the Docker Compose setup, instead of knowing both backends' addresses
directly.

It also handles login as a backend for frontend (BFF): it signs users in
at Keycloak (OpenID Connect), keeps their tokens server-side, and adds the
access token to each proxied request, refreshing it when needed. The
browser only holds an HttpOnly session cookie. Each backend still
validates the token and decides what the user may do. See
`../learning-notes/notes/53-keycloak-oidc.md`.

## Prerequisites

- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)
- `Blog.API` and `blog-notifications` reachable — normally provided by
  `../blog/docker-compose.yml`, which runs this service alongside both.
  See `../blog/README.md`.
- Keycloak for login, at `http://localhost:8180` by default — also
  provided by that Compose file.
- Redis is optional: without `Redis:ConnectionString`, sessions are kept
  in memory and lost on restart.

## Getting started

```bash
cd Blog.Gateway
dotnet run --urls http://localhost:8082
```

Stop the Compose `gateway` service first, since it uses the same port.
Login only works on port 8082: that is the redirect address registered in
Keycloak.

Routes `/api/*` to `http://localhost:8080/` (`Blog.API`) and
`/notification*` to `http://localhost:8081/` (`blog-notifications`) by
default — see the `ReverseProxy` section in `appsettings.json`. Health
check: `/health`.

| Endpoint | Purpose |
|---|---|
| `GET /bff/login?returnUrl=` | Redirects to Keycloak's login page |
| `GET /bff/register?returnUrl=` | Redirects to Keycloak's sign-up page |
| `POST /bff/logout?returnUrl=` | Ends the local and Keycloak sessions |
| `GET /bff/me` | Returns the user's name and email, or 401 if logged out |

`returnUrl` must be on an origin listed in `Oidc:AllowedReturnOrigins`.

## Learn more

Part of the same running C#/.NET learning series as `blog`,
`blog-blazor`, and `blog-notifications` — see `../learning-notes/`
(`./build.sh` there generates a PDF of the whole thing).
