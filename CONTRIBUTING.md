# Contributing to X-Ray

Thanks for wanting to help. X-Ray is a small project with one maintainer, so the process below exists to make sure
nobody spends days on a pull request that can't be merged.

## 1. Open an issue first

Every pull request starts from an issue that the maintainer has agreed to:

1. **Search** the [open issues](https://github.com/jobinlawrance/jellyfin-xray/issues) to see if it's already there.
2. **Open an issue** with the right template:
   - **Bug report:** something is broken or shows the wrong thing.
   - **Feature request:** something new, or a change to how X-Ray behaves.
3. **Wait for the `accepted` label.** The maintainer adds it once the idea fits the project and the approach is agreed.
   Discussion before the code saves everyone's time.

Small fixes are the exception: typos, broken links, or a one-line bug fix with an obvious cause can go straight to a pull
request. Tick "This is a small fix" in the pull request template.

## 2. Say whether AI helped

X-Ray itself is developed largely with AI assistance, and that's fine for contributions too. It just has to be said.
The pull request template asks whether AI tools helped write the change, and which ones. You remain responsible for
every line: read it, understand it, and test it as if you had written it by hand.

The Jellyfin community spaces (its forums, subreddit and the official Jellyfin repositories) don't allow AI-written posts,
issues or pull requests. Please respect that if you mention X-Ray there.

## 3. Make the change

### What makes a pull request easy to merge

- **One issue, one pull request,** kept as small as it can be.
- **Evidence for anything that changes results.** Face detection, clustering or naming changes need measurements on
  real titles: what was named before and after, how many names changed, and whether any became wrong. A unit test alone
  isn't enough, since thresholds are easy to overfit to one film. [#6](https://github.com/jobinlawrance/jellyfin-xray/pull/6)
  is a good example of the kind of numbers that help.
- **Tests** for new logic in `XRay.Core`, next to the existing ones in `tests/XRay.Core.Tests`.
- **Documentation** in the same pull request: the README for anything an admin or viewer notices, and `docs/openapi.yaml`
  for any change to the API.

### Rules that aren't up for debate

These come from how X-Ray has to behave on other people's servers:

- **Nothing leaves the server.** No telemetry, no analytics, no crash reporting to third parties, and never upload faces,
  voices or their fingerprints anywhere.
- **Closed set only.** Faces are matched against the title's own cast, never recognised as celebrities in general.
  Unsure matches stay hidden.
- **Never load GPU libraries into Jellyfin's own process.** GPU work runs in the separate `xray-gpu` program, because
  Intel's driver crashes Jellyfin's Docker image.
- **Don't touch the user's media metadata.** No chapters, subtitles or file changes beyond the `.xray.json` result.
- **Keep the API compatible.** Other apps build on `/XRay/Items/{id}`. Add fields; don't rename or remove them.
- **GPL-3.0.** Contributions are accepted under the project's licence.

### Building and testing

You need the .NET 9 and .NET 10 SDKs, Node.js 20, Python 3 and ffmpeg 7 or newer.

```sh
dotnet build                       # plugin, core, CLI and GPU worker
dotnet test tests/XRay.Core.Tests  # unit tests (need ffmpeg on the path)
(cd web && npm ci && npm run build) # web overlay: type check and bundle
./package.sh                        # the plugin zips, as released
```

To try a change on a video without Jellyfin, see
[Try it on a file without Jellyfin](README.md#try-it-on-a-file-without-jellyfin).

### Style

- Follow the code around you. Nullable reference types are on, and the build treats warnings as errors.
- Comments say *why*, not *what*.
- Commit messages: a short summary in the imperative ("Name both twins when…"), then a body explaining why.

## 4. Open the pull request

Fill in the template. It links the issue (`Closes #123`), says how you tested, and records whether AI helped.

### What happens next

- **Right away:** CodeRabbit reviews the change, and a check confirms the pull request links an issue and answers the AI
  question.
- **After the maintainer approves the run:** the build, unit tests, web checks, CodeQL security scan and dependency
  review. These cost compute, so for contributors outside the project they start only once the maintainer has looked at
  the pull request.
- **Review:** expect questions. Changes that affect what viewers see are tested on real titles before merging.

## Testing on your hardware

No code needed: if you have a GPU or a machine we can't test on GitHub, see [TESTERS.md](TESTERS.md).

## Security problems

Please don't open a public issue. See [SECURITY.md](SECURITY.md).
