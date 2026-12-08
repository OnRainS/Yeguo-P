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
## Velopack channel (v0.2.0 and later)

The legacy `update.json` remains for v0.1.x clients. Do not point it to the
Velopack portable ZIP: this is a different installation layout.

Build on Windows with `python build.py --velopack`. The version comes from
`YeGuo-P/YeGuo.UI.Prototype.csproj`; the pinned packer is Velopack 1.2.161.
The output is under `../Build/Velopack/Releases`.

- Portable ZIP: first installation / manual migration only. Extract to a new
  directory, not over the legacy layout. Start the root launcher.
- Full `.nupkg`: required for every version, including when a delta exists.
- Delta `.nupkg`: optional; build using the previous full package in the same
  release output directory. Preserve previous packages for supported upgrades.
- `releases.win-x64.json`: generated feed; publish at the repository root only
  after verifying all referenced packages are available.

Publish the GitHub Release with tag `v<version>` and the original, unrenamed
package filenames. Verify exact Size and SHA256 of every referenced full/delta
asset against the generated feed. Test the public package URLs without login.
Update the static feed on `main` last. Never advertise an incomplete release.
Keep the previous full packages and feed backup for recovery. Do not publish
private smoke versions or test feed paths. Use an isolated local feed for tests.

For v0.1.x migration, close both applications; extract the new portable ZIP to
an empty directory. Copy the old UserData and any storage pointer using
`YeGuo-P/Tools/MigratePortableData.ps1` before launching the new package.
The migration script preserves the old directory, verifies copied file hashes,
and refuses to overwrite an existing destination. In the new layout UserData
is outside `current`, and updates replace only version-managed files.

Checks before moving the public feed: launch clean portable ZIP, migrate an old
installation, install two consecutive versions, check normal exit and explicit
restart, verify custom storage and UserData, test interrupted downloads and
full-package fallback, and verify public feed and release asset hashes.
