# Operations

This guide describes how to run Pengu with Docker behind a reverse proxy.

## Configuration

| Variable | Required | Purpose |
|---|---|---|
| `ConnectionStrings__Database` | yes | PostgreSQL connection string, for example `Host=database;Database=pengu;Username=pengu;Password=<password>`. Without it, the application stops and names the variable. |
| `Discord__Token` | no | Token of the bot, see [discord.md](discord.md). Without it, the bot stays offline. |

## Container

```yaml
services:
  pengu:
    image: ghcr.io/thoenissen/pengu:latest
    container_name: pengu
    restart: unless-stopped
    environment:
      ConnectionStrings__Database: "Host=database;Database=pengu;Username=pengu;Password=${PENGU_DATABASE_PASSWORD}"
      Discord__Token: "${PENGU_DISCORD_TOKEN}"
    networks:
      - database
      - proxy

  database:
    image: postgres:18
    restart: unless-stopped
    environment:
      POSTGRES_DB: pengu
      POSTGRES_USER: pengu
      POSTGRES_PASSWORD: "${PENGU_DATABASE_PASSWORD}"
    volumes:
      - database:/var/lib/postgresql
    networks:
      - database

volumes:
  database:

networks:
  database:
  proxy:
    external: true
```

Put the token and the database password into an `.env` file next to the Compose file and restrict access to that file. Use only letters and digits in the password, because other characters can have a special meaning in the connection string.

- The container listens on port `8080`, runs as a non-root user and contains no shell.
- Run exactly one instance per token.

## Database

Pengu creates and updates its schema on startup, before the bot and the web interface start.

- While the database is not reachable, Pengu waits, logs a warning after every failed attempt and tries again five seconds later. It does not listen on its port until the schema is complete.
- A wrong password or a malformed connection string stops the application, because waiting does not fix it.

### Backup

```shell
docker compose exec -T database pg_dump -U pengu -Fc pengu > pengu.dump
```

Create a backup before every update. It contains the Data Protection keys unencrypted, so protect it like a secret.

### Restore

This replaces the current database with the backup:

```shell
docker compose stop pengu
docker compose exec -T database dropdb -U pengu --force pengu
docker compose exec -T database createdb -U pengu pengu
docker compose exec -T database pg_restore -U pengu -d pengu --exit-on-error < pengu.dump
docker compose start pengu
```

A backup of an older version works as well; Pengu updates its schema on startup.

## Reverse proxy

- Forward the domain, for example `pengu.example.com`, to port `8080` and terminate TLS in the proxy.
- Forward WebSocket connections; interactive components use them.
- Pengu trusts the `X-Forwarded-*` headers of any proxy, so do not expose its port to the internet directly.
- The web interface has no sign-in yet. Restrict access in the proxy if it should not be public.

## Health and logs

- `GET /health` answers `200` while the web application runs and the database is reachable, and `503` when the database is lost. It does not cover the connection to Discord; the start page shows its state.
- Until the database is reachable for the first time after a start, the port is closed, so the reverse proxy answers with its own error, usually `502`.
- Logs are written to the console as structured JSON.

## Updates

Create a [backup](#backup) first.

```shell
docker compose pull
docker compose up -d
```

`latest` follows `main`. Pin a version tag to update deliberately.
