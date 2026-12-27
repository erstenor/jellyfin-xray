# Security policy

## Reporting a vulnerability

Please report security problems privately, through
[GitHub's private vulnerability reporting](https://github.com/jobinlawrance/jellyfin-xray/security/advisories/new),
not in a public issue.

Include what an attacker could do, the X-Ray and Jellyfin versions, and the steps to reproduce it. You should hear back
within a week.

## Supported versions

Only the latest release gets fixes. Jellyfin updates plugins from the catalogue automatically, so most servers move to it
quickly.

## Scope

In scope: the plugin's API endpoints, the web overlay injected into Jellyfin's web player, the files X-Ray downloads
(models, GPU libraries, all pinned by checksum) and how it runs ffmpeg and the `xray-gpu` program.

Out of scope: vulnerabilities in Jellyfin itself, ffmpeg or ONNX Runtime, which should go to those projects.
