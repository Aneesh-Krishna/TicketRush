# ADR-0003: Dependency licensing

- **Status:** Accepted
- **Date:** 2026-12-04

## Context
Several popular .NET libraries moved to commercial licenses: **MediatR**, **AutoMapper**, **MassTransit v9** and **FluentAssertions v8**. Adding them without checking would create license risk for any company that later uses this code, and it would mean depending on things I can't explain the need for.

Plan rule 6 ("explain before you add"): before adding any library, write two lines on what problem it solves and what I'd use without it.

## Options considered
1. **Use the commercial libraries** (buy or rely on community licences). Familiar APIs, but adds license and cost risk and hides simple mechanics behind a framework.
2. **Pin the last open-source versions.** Avoids cost now, but leaves us on unmaintained versions with no security fixes over time.
3. **Replace each with something we own or an open-source alternative**, chosen per library.

## Decision
- **MediatR →** a small hand-written command/query dispatcher.
- **AutoMapper →** manual mapping (explicit code, checked by the compiler).
- **MassTransit →** pin **v8** (still open source), or use **Wolverine**. Decide in Phase 3 with its own ADR.
- **FluentAssertions →** **Shouldly** or plain xUnit asserts.

## Consequences
- **Easier:** no license risk; I understand and can explain every piece (a dispatcher is ~50 lines; manual mapping fails at compile time, not at runtime).
- **Harder:** a little more code that I own and maintain.
- **We now have to:** follow plan rule 6 for every new package, and check the license and maintenance status as part of reviewing a dependency upgrade.

## What would make us revisit this
A library's license or maintenance status changes (Dependabot PRs are the trigger to check), or the hand-written dispatcher grows features (pipelines, behaviours) to the point where a maintained open-source option would be cheaper.
