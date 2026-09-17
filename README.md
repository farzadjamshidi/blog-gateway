# Blog.Gateway

A reverse proxy (YARP) sitting in front of `Blog.API` and
`blog-notifications` — the single entry point `blog-blazor` talks to in
the Docker Compose setup, instead of knowing both backends' addresses
directly. Routing only — no auth logic lives here; each backend still
validates JWTs independently. See
`../learning-notes/notes/45-api-gateway-in-practice.md`.

## Prerequisites

- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)
- `Blog.API` and `blog-notifications` reachable — normally provided by
  `../blog/docker-compose.yml`, which runs this service alongside both.
  See `../blog/README.md`.

## Getting started

```bash
cd Blog.Gateway
dotnet run
```

Routes `/api/*` to `http://localhost:8080/` (`Blog.API`) and
`/notification*` to `http://localhost:8081/` (`blog-notifications`) by
default — see the `ReverseProxy` section in `appsettings.json`. Health
check: `/health`.

## Learn more

Part of the same running C#/.NET learning series as `blog`,
`blog-blazor`, and `blog-notifications` — see `../learning-notes/`
(`./build.sh` there generates a PDF of the whole thing).
