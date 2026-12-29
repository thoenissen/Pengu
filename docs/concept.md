# Pengu – Project Concept

This document is the single source of truth for the scope and architecture of Pengu. GitHub issues reference the sections below. It is a first draft: the features are not defined yet, see [Open Decisions](#6-open-decisions).

## Table of Contents

1. [Vision](#1-vision)
2. [Fixed Constraints](#2-fixed-constraints)
3. [Architecture](#3-architecture)
4. [Configuration](#4-configuration)
5. [Repository, CI/CD and Development Workflow](#5-repository-cicd-and-development-workflow)
6. [Open Decisions](#6-open-decisions)

---

## 1. Vision

Pengu is a self-hosted Discord bot that covers several purposes in one bot, together with a web interface.

## 2. Fixed Constraints

| Area | Decision |
|---|---|
| Runtime | .NET 11 |
| Bot | Discord.Net, slash commands |
| Web interface | Blazor Web App |
| Structure | One application for the bot and the web interface |
| Hosting | Docker; TLS is terminated by a reverse proxy |
| Code style | `Reihitsu.Analyzer` (warnings as errors) and `reihitsu-format` (`Reihitsu.Cli`) |
| Code language | **English only**: code, comments, commit messages, documentation, issues |
| UI languages | English (default) and German |
| License | MIT |

## 3. Architecture

One ASP.NET Core process hosts the bot as a background service and the web interface. This keeps deployment to a single container and lets both use the same services without an API between them. Consequently there is exactly one instance; running several instances with the same token is not supported.

Blazor uses server rendering with optional server interactivity, because the web interface works directly with the services of the process. The code structure is described in [architecture.md](architecture.md).

## 4. Configuration

The only setting is the bot token (`Discord:Token`). It is optional: without it, the application starts and the bot stays offline.

The bot uses the unprivileged `Guilds` gateway intent only. Features that need more document it in [discord.md](discord.md).

## 5. Repository, CI/CD and Development Workflow

- Issues are implemented by the squad ([`squad/README.md`](../squad/README.md)) in agent sessions: branch, pull request, green CI, merge to `main`.
- `ci.yml` checks the formatting, builds with warnings as errors and runs the unit, integration and script tests.
- `release.yml` runs CI on `main` and on tags `v*`, then publishes the image to `ghcr.io/<owner>/pengu`: `latest` and `sha-<short>` from `main`, the semantic version from tags.
- `codeql.yml` analyzes the code on pull requests, on `main` and weekly.
- Dependabot updates NuGet packages, GitHub Actions and Docker images weekly. GitHub Actions are pinned to commit SHAs, base images to digests.
- Integration tests need Docker and carry the trait `Category=Integration`.

## 6. Open Decisions

- **Features**: which purposes the bot covers, and in which order.
- **Audience**: one Discord server or several.
- **Database**: whether features need persistence, and which database. Until then, nothing is stored; the Data Protection keys do not survive a new container either.
- **Sign-in**: who may use the web interface and how they sign in, for example with Discord. Until then, the web interface is public and must not show or change anything sensitive.
