# Operations

This guide describes how to run Pengu with Docker behind a reverse proxy.

## Configuration

| Variable | Required | Purpose |
|---|---|---|
| `Discord__Token` | no | Token of the bot, see [discord.md](discord.md). Without it, the bot stays offline. |

## Container

```yaml
services:
  pengu:
    image: ghcr.io/thoenissen/pengu:latest
    container_name: pengu
    restart: unless-stopped
    environment:
      Discord__Token: "${PENGU_DISCORD_TOKEN}"
    networks:
      - proxy

networks:
  proxy:
    external: true
```

Put the token into an `.env` file next to the Compose file and restrict access to that file.

- The container listens on port `8080`, runs as a non-root user and contains no shell.
- Run exactly one instance per token.

## Reverse proxy

- Forward the domain, for example `pengu.example.com`, to port `8080` and terminate TLS in the proxy.
- Forward WebSocket connections; interactive components use them.
- Pengu trusts the `X-Forwarded-*` headers of any proxy, so do not expose its port to the internet directly.
- The web interface has no sign-in yet. Restrict access in the proxy if it should not be public.

## Health and logs

- `GET /health` answers `200` while the web application runs. It does not cover the connection to Discord; the start page shows its state.
- Logs are written to the console as structured JSON.

## Updates

```shell
docker compose pull
docker compose up -d
```

`latest` follows `main`. Pin a version tag to update deliberately.
