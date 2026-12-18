# 1 million requests to a .NET API

A small shop API in .NET 10 with PostgreSQL, written four times: one slow version with common mistakes, then three versions that each add one fix. A small load tool sends 1 million requests to each one and writes down what happened.

The post that explains it: [I sent 1 million requests to a .NET API](https://moath.162-35-26-105.sslip.io/posts/one-million-requests)

## What the API does

| Request | Share of the traffic | What it does |
|---|---|---|
| `GET /categories/{category}/top` | 70% | The ten best selling products of a category |
| `GET /products/{id}` | 25% | One product |
| `POST /orders` | 5% | Saves an order and sends an email (the email is a fake that waits 150 ms) |
| `GET /reports/sales` | only the noisy client | A heavy report that reads every order |

The data: 5,000 products in 20 categories and 60,000 orders at the start.

## The four stages

| Stage | What changes | Where |
|---|---|---|
| 0 | The slow version. Blocking calls, no index, adding up in C#, the customer waits for the email | `SlowVersion.cs` |
| 1 | Less work per request: async, an index, one query that adds up in the database | `FixedVersion.cs`, `SeedData.cs` |
| 2 | Stage 1 + the top sellers answer is cached for 10 seconds | `FixedVersion.cs`, one line: `CacheOutput` |
| 3 | Stage 2 + the email goes to a queue, the customer gets the answer at once | `Email.cs`, `FixedVersion.cs` |

There is also a rate limit on the heavy report, off by default: `Shop__ReportLimitPerSecond`.

## What I measured

1 million requests on 200 connections, API + database + load tool all on one PC (Intel i9-9900K, 8 cores, 64 GB RAM, Windows 10, PostgreSQL 17 in Docker). No request failed in any run.

| Stage | Time for 1 million | Requests per second | Half of requests under | 99% under |
|---|---|---|---|---|
| 0. Slow version | 55 min 12 s | 302 | 668 ms | 1,095 ms |
| 1. Less work per request | 7 min 28 s | 2,234 | 60 ms | 338 ms |
| 2. + cache | 46 s | 21,531 | 0.3 ms | 171 ms |
| 3. + queue | 35 s | 29,007 | 1.4 ms | 53 ms |

How long the customer waits for `POST /orders` (half of the requests):

| Stage | Wait |
|---|---|
| 0 | 743 ms |
| 1 | 245 ms |
| 2 | 167 ms |
| 3 | 41 ms |

In stage 3 the emails are sent in the background. The last one went out 87 seconds after the test ended.

The rate limit, on stage 3, with 300,000 normal requests and one noisy client on 50 connections that calls the heavy report without a stop:

| | Reports the noisy client got | Normal requests per second | 99% of normal requests under |
|---|---|---|---|
| No limit | 4,571 | 13,662 | 104 ms |
| Limit: 5 per second | 85 (581,196 refused with 429) | 16,571 | 88 ms |

The full numbers are in `results/`.

**These numbers are from one PC.** The load tool runs on the same machine and takes CPU from the API, and there is no real network. Your numbers will be different. What carries over is the order of the fixes and the size of each step, not the exact values.

## Run it

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download), Docker and PowerShell 7.

```
pwsh ./run-stage.ps1 -Stage 0 -Requests 50000
pwsh ./run-stage.ps1 -Stage 1 -Requests 50000
pwsh ./run-stage.ps1 -Stage 2
pwsh ./run-stage.ps1 -Stage 3
pwsh ./run-stage.ps1 -Stage 3 -Requests 300000 -Noisy 50 -ReportLimit 0 -Label limit-off
pwsh ./run-stage.ps1 -Stage 3 -Requests 300000 -Noisy 50 -ReportLimit 5 -Label limit-on
```

The script starts PostgreSQL in Docker, fills fresh data, starts the API, sends the requests and stops the API. Without `-Requests` it sends 1 million. Stage 0 with 1 million takes about an hour, so try it with 50,000 first.

When you finish: `docker compose down -v`

## Run the tests

```
dotnet test
```

17 tests. They start their own PostgreSQL in Docker. The main one checks that all four stages give the same answers, so a fix makes the API faster and not different.

## What is not real here

- **The queue lives in memory.** If the process stops, the waiting emails are lost. A real system keeps them in a durable queue (RabbitMQ, Azure Service Bus) or in a database table.
- **The cache lives in memory too**, in one process. With several servers you would use a shared cache like Redis.
- **The rate limit trusts a header** (`X-Client`) to know the client. A real system uses the API key or the signed-in user.
- **One server.** Adding servers is the last step, and it is not measured here. The API keeps nothing of its own between requests except the cache and the queue above, so it is ready for it once those two move out.
