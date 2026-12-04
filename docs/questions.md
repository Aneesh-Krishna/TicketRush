# Question bank

Answer 3 out loud every week, without notes. Keep each answer to 3–5 sentences and link to the code.

## How do you prevent double booking? What if Redis is down?
_Answer after Phase 2._

## A client retries a payment request. What happens, step by step?
_Answer after Phase 3._

## The DB commit succeeded but publishing the message failed. Now what?
_Answer after Phase 3._

## How does your saga recover if the process dies between "charged" and "confirmed"?
_Answer after Phase 3._

## Walk me through a slow query you fixed.
_Answer after Phase 4._

## When would you use Dapper over EF Core?
_Answer after Phase 4._

## Offset vs keyset pagination?
_Answer after Phase 4._

## Explain your cache invalidation. What's a stampede and how did you prevent it?
_Answer after Phase 4._

## How do you make a background job safe when running 3 instances?
_Not answered yet._

## How do you debug a failed request across 4 services?
_Answer after Phase 8._

## What are your SLOs, and what alerts fire when they're at risk?
_Answer after Phase 8._

## How do you secure webhooks? Service-to-service calls? Refresh tokens?
_Not answered yet._

## Walk me through "Sign in with Google" end to end. What do PKCE, state and nonce each protect against?
_Answer after Phase 1._

## OAuth 2.0 vs OpenID Connect? ID token vs access token?
_Answer after Phase 1._

## How do you stop query performance from regressing as the code grows?
_Not answered yet._

## What happens in ASP.NET Core from socket to your endpoint?
_Not answered yet._

## Explain DI lifetimes and a captive dependency bug.
_Not answered yet._

## How does async/await work under the hood? What's thread-pool starvation?
_Not answered yet._

## How did you make your LLM feature reliable, cheap and safe? How do you test it?
_Answer after Phase 6._

## Why a modular monolith? When would you split, and what did splitting cost you?
_Part 1 now (see [ADR-0001](adr/0001-modular-monolith-first.md)); the cost part after Phase 5._

## How did you extract a service without downtime or lost data?
_Answer after Phase 5._

## A service needs data owned by another service. What are your options?
_Answer after Phase 5._

## How do services authenticate to each other? How does the user's identity flow downstream?
_Answer after Phase 9._

## How do you deploy one service without breaking the others (version skew, contract tests)?
_Answer after Phase 9._

## How do you avoid a distributed monolith?
_Answer after Phase 9._

## What do you autoscale on, and what stops autoscaling from overloading the database?
_Answer after Phase 9._

## One downstream service is slow. How do you stop it taking down everything else?
_Not answered yet._

## L4 vs L7 load balancing? Which algorithm did you pick and why?
_Answer after Phase 4._

## An instance dies mid-request. What does the user see? Why aren't POSTs retried automatically?
_Answer after Phase 4._

## Do you need sticky sessions for SignalR? What breaks when you add a second instance? (Data Protection keys, in-memory rate limits, in-memory caches)
_Not answered yet._

## Which Redis eviction policy do you use, and what happens if Redis runs out of memory?
_Answer after Phase 4._

## How do you rate limit accurately across many instances?
_Not answered yet._

## How do you back up the database, and when did you last test a restore?
_Not answered yet._

## Walk me through the OWASP API Top 10 for your system.
_Not answered yet._

## A secret was committed to the repo. What do you do?
_Not answered yet._

## What would you change to handle 100× the traffic?
_Not answered yet._

## Tell me about a bug that took you the longest to find.
_Not answered yet. Pull from the [failure journal](journal/)._

## Tell me about a technical decision you'd make differently now.
_Not answered yet. Pull from the [ADRs](adr/)._
