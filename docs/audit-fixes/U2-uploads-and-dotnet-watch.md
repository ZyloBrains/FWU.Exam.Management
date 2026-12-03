# U2 · Uploading a file no longer stops the app under `dotnet watch`

While the app ran under `dotnet watch`, saving a faculty with a logo stopped it. The log read `File added: .\wwwroot\images\<guid>.png`, then the app exited and `dotnet watch` reported `An unexpected error occurred: System.InvalidOperationException: Unexpected true - file HotReloadMSBuildWorkspace.cs line 158`. Every upload now goes under `wwwroot/uploads`, which `dotnet watch` ignores, and the app keeps running.

U items come from interface problems the user reported on 3 December 2026.

## What was wrong

- **`dotnet watch` crashes when a file appears under `wwwroot`.** This happens with SDK 11.0.100 and hot reload on. The fault is in the tool, not the app, but it takes the running app down with it. It happens for any upload: a student's photo, a tenant logo, a controller signature.
- **Uploads were spread over several folders:**
  - Faculty logos used the helper's default folder, `images`, next to the app's own images. That folder is tracked in git, so each logo also appeared as a new untracked file.
  - Entrance photos, documents and vouchers went to `entrance/…`.
  - Student qualification documents went to `documents`.
  - Neither `entrance/…` nor `documents` is ignored by git. Only `uploads/` is.

## What changed

- **`FWU.Exam.Management.Web.csproj`** adds `wwwroot\uploads\**` to `DefaultItemExcludes`. The folder is no longer part of the project's items, so `dotnet watch` does not react to files saved there.
- **`FileUploadHelper`**: the default folder is `uploads/images` (`DefaultSubfolder`), so an upload that names no folder still lands in `uploads`.
- **Faculty logos** go to `uploads/logos`, like tenant logos.
- **Entrance files** go to `uploads/entrance/photos`, `/documents` and `/vouchers`.
- **Student documents** go to `uploads/documents`.

Files uploaded before this change stay where they are and keep working: each record stores the path it was saved under.

## Why this way

- **Leave the folder out of the project's items, rather than mark the items `Watch="false"`.** `<Content Update="wwwroot\uploads\**" Watch="false" />` was tried first and does not help. A file created while the app runs is not one of the items it marks, so `dotnet watch` still picks it up and crashes.
- **Uploads stay in `wwwroot`.** `UseStaticFiles` serves whatever is on disk, so the stored paths and links keep working, and nothing has to move on the server.
- **One folder for user files.** `uploads/` is already ignored by git. With it out of the project, local test uploads also stay out of publish output.

## How it was checked

In a separate worktree of the repository, on a throwaway database, with `dotnet watch --non-interactive --no-launch-profile` on SDK 11.0.100:

| Setup | File created while the app runs | Result |
| --- | --- | --- |
| No exclusion | `wwwroot/images/<new>.png` | Crash, as in the report; the app stops |
| No exclusion | `wwwroot/uploads/logos/<new>.png` | Same crash: the git-ignored folder is still watched |
| `Content Update … Watch="false"` | `wwwroot/uploads/logos/<new>.png` | Same crash |
| `DefaultItemExcludes` | `wwwroot/uploads/logos/<new>.png` | No reaction; the app stays up and serves the file (200) |
| `DefaultItemExcludes` and the new folders | A faculty saved with a logo through Faculty → Edit | Saved to `/uploads/logos/<guid>.png` and served as an image. No reaction from `dotnet watch`; the app stays up. |

The test suite passes in that worktree: 621 tests, excluding the 3 `KnownFailure` tests (H19).

## Deploying it

- No database change, no setting.
- `wwwroot/uploads` is no longer copied by `dotnet publish`. That only matters for a machine that keeps uploads in its working folder; the deploy builds from a fresh checkout, which has none.

## Left open

- **A faculty logo uploaded before this change** in a local database sits in `wwwroot/images` and shows as an untracked file in git. Keep it out of commits, or upload the logo again and delete the old file.
- **`wwwroot/organization`** holds older uploaded images that are committed to git. No code writes there any more.
