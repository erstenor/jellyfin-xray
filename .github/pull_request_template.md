<!--
Thanks for contributing! Please read CONTRIBUTING.md first.
Pull requests need an issue the maintainer has accepted, except for small fixes such as typos.
-->

## Issue

Closes #

- [ ] This is a small fix (a typo, a broken link, an obvious one-line bug) with no issue.

## What and why

<!-- What changes, and why this approach. Mention anything you considered and rejected. -->

## How it was tested

<!--
Unit tests, and what you tried by hand: Jellyfin version, clients, GPU if relevant.
For changes to detection, clustering or naming, give before/after numbers on real titles: time named, names changed,
names that became wrong.
-->

## AI assistance

<!-- Tick exactly one. AI help is welcome; it just has to be disclosed. -->

- [ ] No AI tools were used.
- [ ] AI tools helped write this change. Tools and how they were used:

## Checklist

- [ ] The change is as small as it can be and covers one issue.
- [ ] New logic has tests, and `dotnet test tests/XRay.Core.Tests` passes.
- [ ] The README, `APPS.md` or `docs/openapi.yaml` are updated where admins, viewers or API users would notice the change.
- [ ] Nothing is sent off the server, and no GPU library is loaded into Jellyfin's own process.
