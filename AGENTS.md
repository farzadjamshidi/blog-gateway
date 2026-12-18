<!-- bmad:context -->
<!-- Verified 2026-12-18 against af66be4. Managed by bmad-project-context; edits inside this block are replaced on refresh. Keep anything you want preserved outside the markers. -->

## blog-gateway

The browser's only entry point to the blog: a YARP reverse proxy on ASP.NET Core 8 that also handles login (a "backend for frontend"). It signs users in at Keycloak, keeps their tokens in Redis, and adds the access token to proxied requests. Part of the `blog-bmad` workspace, whose `AGENTS.md` holds the rules shared with the other repos.

## Policy

- Never push to `master`; use a branch and a PR with code review.
- Never send a token to the browser, in a response body, header or cookie. The browser gets only the HttpOnly `bff_auth` cookie.
- Pass every `returnUrl` through `OidcSettings.ValidateReturnUrl`; skipping it creates an open redirect.
- Keep logout a POST. As a GET, other sites could log users out.
- Leave permission checks to the backends; the gateway only attaches the token.

## Where things are

- Login, logout, session and token refresh: `Blog.Gateway/Bff/`
- Token attachment for proxied requests: the request transform in `Blog.Gateway/Program.cs`
- Routes and backend addresses: `ReverseProxy` in `Blog.Gateway/appsettings.json`. A path outside `/api/*` and `/notification*` needs a new route there.
- Client registration and redirect URIs: `keycloak/realm-blog.json` in the `blog` repo

## Running and verifying

- To run from source, stop the Compose gateway, then use `dotnet run --urls http://localhost:8082` in `Blog.Gateway/`. Login fails on the default port 5169, because Keycloak only allows redirects to 8082.
- There are no tests or CI here. After changing `Bff/` or the proxy transform, run the full stack and check login, an API call, live notifications and logout.
- Set `Logs__LogLevel=Information` to see messages such as token refreshes; the default is `Warning`.

## Conventions that differ from defaults

- Do not add retries to proxied calls; a repeated POST could be applied twice. `blog-blazor` already retries, and the gateway only has a circuit breaker per backend.
- When refreshing tokens, update the session under its existing key with `RedisTicketStore.RenewAsync`. Calling `SignInAsync` creates a new key and logs out parallel requests.
- Keep the OIDC response mode as `query` and its cookies as `SameSite=Lax`. The defaults need HTTPS and fail locally with "Correlation failed".
- Do not add `UseHttpsRedirection()`; the containers serve HTTP only.

## Known pitfalls

- Parallel token refreshes are safe only while refresh-token rotation is off in Keycloak. Add a per-session lock before turning it on.
- Use `TraceId` to follow a request across services. `RequestId` is removed from the logs.

<!-- /bmad:context -->
