# Software update manifest

The application checks this static file instead of the GitHub Releases API:

`https://raw.githubusercontent.com/OnRainS/Yeguo-P/main/update.json`

This avoids consuming the unauthenticated GitHub REST API rate limit. The client
sends a cache-bypass query and `Cache-Control: no-cache` request headers. The
installer still downloads the ZIP from the GitHub Release and verifies its
SHA-256 and exact file size before allowing installation.

## Updating after a release

After uploading `YeGuo-P-win-x64.zip` to a published GitHub Release, update the
matching entry in `update.json` and push it to `main`. Keep the latest stable
release in the list; preview builds may also be listed with `prerelease: true`.

Each release entry must contain:

- `tagName`: release tag, including the `v` prefix.
- `prerelease`: whether this is a preview release.
- `htmlUrl`: the public release page.
- `assets`: uploaded assets, including the Windows x64 ZIP with `state`,
  `browserDownloadUrl`, exact `size`, and GitHub's `sha256:` `digest`.

Do not publish a manifest entry until the ZIP upload is complete and its size
and digest have been verified against the actual Release asset.