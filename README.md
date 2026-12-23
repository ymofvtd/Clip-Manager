# VideoTrayApp

A Windows system tray app that monitors video folders and helps organize/rename video files.

All clip operations and duration tracking process only `.mp4` files (case-insensitive, including `.MP4`). Other formats are ignored and remain untouched. Reference clip pickers and saved presets require an MP4 path; the app does not convert formats.

## Current Version

2.2.22

The native desktop redesign replaces the main window with **Overview**, **Archive**, **Batches**, **Find & clean**, **Rename & shuffle**, **Activity**, and **Settings**. All nine actions remain available. Configure a tool, **Analyze / refresh preview**, inspect exact paths and proposed actions, then **Review and run**. Opening a destination or applying a preset never starts file changes. Results and recovery details stay in Activity. Light, Dark, System and Windows High Contrast share native controls.

Implementation and acceptance evidence are recorded in [plan.md](plan.md), [the redesign audit](docs/ux/bug-audit.md), [screenshots](docs/ux/screenshots), and [the acceptance record](docs/ux/acceptance.md). Physical DPI/Narrator, removable/full-drive, production-library, and real update/logoff acceptance remain pending. Version 2.1.12 is the prior feature baseline; this redesign is published through the main-branch release workflow.

First launch opens visibly with optional setup; startup registration is opt in. Clicking **X** follows **Settings → General → Close window to tray**. Tray **Exit** cancels foreground work, awaits recovery, and drains background Archive. Left click or a second app instance activates the existing window.

## Watch multiple folders

Open **Settings → Duration tracking** or the tray's **Duration tracking** entry. Add or paste each root, remove roots you no longer want, then **Save tracking roots**. Removing all roots disables tracking. The working folder for naming/shuffle actions is configured separately in Overview.

Each watched folder and its immediate subfolders gets its own total-duration marker, such as `90M30S.txt`, based on the videos directly inside that folder. Totals refresh automatically when clips are added, modified, renamed, moved or deleted. Empty folders have their duration markers cleared; other text files are preserved. Overlapping watched folders are supported. Tracking pauses for preset operations and Shuffle Batches, then refreshes every watched folder afterward.

Quick stats below **Settings** in the sidebar show each tracked root's combined duration, including its immediate subfolders. Unavailable roots and partial totals are labeled. The **Archive** button shows its live state and pending count in a small status line, with an active dot while Archive is running.

The list is saved in `%APPDATA%/ClipsManager/watch_folders.json` and restored on restart. Your existing single-folder setting is migrated automatically. Unavailable folders stay in the saved list and are retried when you save the list, restart the app, or finish a preset operation.

## Archive

Open **Archive** from navigation or the tray. Add one or more source folders and choose a separate archive destination. Only MP4 files directly inside each source are included; add a subfolder separately to include its files. Repeated source folders are deduplicated. Links/junctions and linked ancestors are excluded. The destination and sources cannot contain one another. Archive settings are separate from duration tracking. Advanced scheduling exposes interval, settling and aggregate I/O units. Capacity checks run asynchronously and report unknown/unavailable drives explicitly. Catalog details are loaded on request in pages of up to 1,000 locations.

Use **Add route** to configure multiple named archives, such as **Current clips → Clip archives** and **Final exports → Archived compilations**. Choose each route, set its sources and destination, choose **Watch continuously**, then **Start**. Each route has independent speed, settling, pending files, status, log and catalog. Switching routes keeps the others running. **Save route** retains configuration without starting; switching routes also saves edits. Start/Pause/Resume/Stop apply to the selected route; the tray offers **Pause all archives**, **Resume all archives**, and **Stop all archives**. Stop a route before editing or removing it. Removing a stopped route retains its archived files and catalog. Destinations must be separate and cannot overlap another route's sources. Foreground operations take priority over all routes; an idle route or its Slow scheduling interval leaves other routes free to copy.

**New copies** go into month folders such as `2026-11` and `2026-12` inside the chosen destination. Archive uses only the MP4’s embedded creation timestamp in local time, just like **Best of the month**. Windows file creation, modification, copy and import times never determine the month. Editing or re-exporting a clip may replace its embedded timestamp. New clips without a usable timestamp go into `Unknown date`. Use **Load archive details → Catalog month** to filter across all catalog pages and open clips or their containing folders.

**To organize an existing archive**, select its route and click **Stop** if it is running. Check the archive destination, then click **Organize by month…**. The preview lists loose MP4s in that folder, their embedded creation dates and exact destinations. Check **Include clips from other subfolders** before previewing to also move clips out of earlier batches. The scan skips month folders, `Unknown date`, `Backup` and links. Undated clips stay where they are. Review the list, then confirm **Move … reviewed clips**. Filtering the preview only changes what is visible. The move keeps filenames and duplicates, adding `__1`, `__2`, etc. for occupied names. It updates the catalog and leaves source files alone. Cancellation or failure attempts to restore the original paths. See **Activity** for results and recovery issues. Select **Watch continuously** and **Start** again to resume watching.

**To number existing clips**, stop the route and click **Number by creation time…** beside **Preserve original filename**. Choose **All months** or a single month, review the filenames, then confirm **Rename … reviewed clips**. The earliest recording in each `YYYY-MM` folder becomes `1.mp4`, followed by `2.mp4`, `3.mp4` and so on. Only MP4s directly in the folder with a matching embedded creation month are eligible. Undated clips, clips in the wrong month, links and nested folders stay untouched. Use **Organize by month…** first for loose clips. The text filter only changes the rows you see.

Numbering updates the catalog and leaves sources and the route’s naming preference alone. It stops if a required name is occupied by an unrelated file or folder. Run it again after adding clips to put earlier recordings in the right position. This can change existing numbers.

**Start** and Archive presets copy and verify clips without moving existing files. Each new clip is copied to an owned temporary file, flushed, read back, and verified by size, duration, and full SHA-256. Sources are held open against content writes/deletion during processing. Only a verified copy is published. Enable **Preserve original filename** for each route that should keep source filenames and extensions. Name conflicts within a month add `__1`, `__2`, etc. without overwriting files or folders. The checkbox is saved independently per route and in Archive presets. With it unchecked (the default), new copies use a full-hash filename and the original extension. Occupied hash filenames with different content are reported and never overwritten. Changing this option applies to new copies. Existing destination MP4 files are indexed recursively under their current names, including Shuffle Batches layouts. Identical content in another MP4 file is reused. Original names, source paths, source-root labels, and archive locations remain in a versioned JSON index.

Choose **Run once** (Watch continuously unchecked) or **Watch continuously**, independently of **Fast** or **Slow**. Fast runs one clip at a time without an intentional interval or I/O cap. Slow defaults to a 120-second minimum interval between clip starts and an optional 20 MB/s aggregate limit across application-controlled content reads and writes, including hashing and verification. MB/s means 1,000,000 bytes per second; actual copying is slower because verification adds passes. Metadata and filesystem caching affect observed disk usage. Settling defaults to 10 seconds with unchanged size/time; locked or growing clips remain pending.

Use **Start**, **Pause**, **Resume**, and **Stop**. Closing the window keeps active routes in the tray; Exit stops background work safely. Explicitly enabled continuous watching resumes independently for each route on later app launches. Stop disables that route's automatic resume; Start remembers the selected mode again. Watchers queue/debounce direct-folder arrivals and reconcile every five minutes and after overflow/errors. Each route's event queue is bounded at 4,096 paths; overflow schedules reconciliation. Unavailable sources receive backoff/reconciliation, and an unavailable/full destination suspends its route's copying with a persistent status warning. Run-once failures stop retrying a clip after three attempts; Start rediscovers unfinished work.

Continuous watching shows **Archiving started** when it starts copying clips, including after automatic startup resumption. One notification covers the batch across all watched routes. Another is allowed after all watched routes have had no pending clips for five minutes; long copies, Slow intervals, settling, pauses and retries do not cause per-clip notifications. Routine scans and already archived clips stay silent. This is enabled by default and can be disabled in **Settings → General → Notify when watched archiving starts**, independently of operation completion notifications.

The status window shows queued clips, byte progress, copied/verified and already-archived counts, failures/retries, last success, warnings, and a bounded log. Foreground clip operations take priority, interrupt an incomplete background copy, and requeue it; watchers stay subscribed. Completed verified copies survive cancellation. Restart reconciliation recovers a finalized copy even if publication was interrupted before its index save. Only exact temporary paths recorded as owned by this archiver are cleaned up. Archive writes use a non-video temporary extension to avoid repeated duration refreshes. Shuffle Batches can still move/rename archive clips; reconciliation finds their new locations and recopies missing content when a source survives.

Settings, per-destination indexes, and per-route bounded shutdown logs are stored atomically under `%APPDATA%/ClipsManager` (`archive_routes.json`, `archive_index_*.json`, `archive_log_*.json`). Existing `archive_settings.json` configuration becomes the first route automatically; its destination catalog and cached verification receipts are retained. Archive presets fill the selected route, support source lists and speed settings, and always run once. Older Target/UseWorkingFolder and Destination settings resolve to the same folders with the new copy-only behavior. Completed copies are independent of preset rollback.

When processing clips, Archive also saves origin information in its catalog: embedded MP4 creation time (when available), original filename/path and source root, the observed source filesystem creation/modification times, and the first cataloged verification time. Select a clip in **Archive → Catalog** to inspect these details. Source filesystem creation time can reflect an earlier copy; it is labeled separately from embedded creation time. Origin information stays associated with content when archive clips are renamed or reshuffled. MP4 bytes stay unchanged. Existing catalog records acquire the new fields when their source is next processed, such as **Recheck all content once**; routine unchanged-file checks retain their fast path. The catalog stays in this app's data folder, so retain it alongside the archive if you need original paths/names after moving to another computer. **Seek clips** reads the embedded timestamp directly from the clip, independently of the catalog.

Archive saves its file cache across restarts and app updates. Startup and periodic reconciliation enumerate paths and check file identity, size, creation/write/change times, hashing only new or changed archive files. **Run once**, archive presets, and **Watch continuously** skip an already verified source when both it and an archived copy retain their protected-file stamps; unchanged historical clips do not take settling or Slow scheduling slots. Quiet reconciliations do not rewrite an unchanged index. Status separates **Skipped unchanged (metadata checked)** from copies whose content was read and verified. New clips still receive full copy and read-back verification, and changed or missing copies trigger checking/recovery. Choose **Recheck all content once** in Archive's Mode for a full read/hash of archive and source content; this mode cannot auto-resume as continuous watching. The first launch with an older index needs one content scan to populate the new cache. Filesystems without reliable change stamps fall back to full checking. Metadata checks cannot detect silent disk corruption that leaves all file metadata unchanged; use the full recheck when an integrity audit is needed.

A queued clip is not protected until a copy is verified. Clips deleted before processing, while the app is closed, or while the destination is unavailable can still be lost. Slow mode leaves a longer gap; pending and unavailable status remain visible.

## Seek duplications

Open **Find & clean → Seek duplications** and configure directories A and B. Subfolders are included by default. Analyze finds exact size/duration/SHA-256 identity groups represented in both selections and includes every matching path. Copies entirely within one selection are excluded. Overlapping paths appear once. Hard-link aliases are labeled as the same underlying file and stay Keep; they do not represent independently reclaimable content. Re-encoded or edited clips are outside this action's scope.

Directory **A** defaults to **Keep**; matching duplicate copies found only in directory **B** are automatically marked **Recycle**, including matches in subfolders. Unique B clips are untouched. Shared A/B paths and hard-link aliases default to Keep. The table shows group, A/B and folder context, filename, size, duration, and modified time; selected-file details reveal full paths and content/physical identities. Use **Open clip**, **Open containing folder**, or **Copy path**, then adjust individual copies with **Keep / Recycle selected row** or Space. Leave at least one kept copy per group. Filtering and sorting preserve hidden choices; refreshing preserves both Keep and Recycle choices for unchanged file identities and directory roles. **Review and run** confirms exact selected paths, keeper context, and known content bytes before recycling. Analysis only marks choices; files change after confirmation.

Both kept and selected copies are verified again immediately before recycling. A kept copy stays open against writes/deletion throughout its group. A missing/changed keeper skips that group; a changed selected copy stays untouched. Only the Recycle Bin is used; unavailable recycling reports an error with no permanent-delete fallback. Cancellation stops further deletions and reports completed versus untouched copies; earlier successful recycling is not automatically reversed. Unreadable paths and cancelled scans are reported separately from a complete scan with no duplicates. Presets can save A/B paths and recursion, but always open the individual review and final confirmation.

## Transcribe clips

Open **Find & clean → VOD workspace** and select the folder containing your VODs and **Open Clip Library.cmd**. **Transcribe VODs** opens the existing transcription tool with that folder selected. **Open Clip Library** launches review and Premiere export. **Open Premiere exports** opens the workspace’s `Finished` folder. Clips Manager remembers the workspace after a successful action.

Open **Find & clean → Transcribe clips**. Choose **One clip** to select an MP4 or **Folder** to transcribe every MP4 directly inside a folder. Enable **Include subfolders** to process nested clips too. Choose **Transcribe**. Each result is a UTF-8 file beside its video. For example, `Clip 01.mp4` produces `Clip 01.transcript.txt`. If an older transcript lacks timestamps, select its MP4 and transcribe again to save `Clip 01.transcript.timestamped.txt` alongside the original. The app skips clips that already have timestamped output. Clips with no detected speech appear in the results without a new transcript file. Cancel stops the run and keeps completed transcripts.

Clips Manager uses Windows Media Foundation to decode the MP4 audio and runs speech detection and recognition on your CPU. The first run with non-silent audio downloads Silero VAD (about 0.9 MB). The first run with detected speech downloads multilingual Whisper Base (about 148 MB). Both are cached in `%APPDATA%\ClipsManager\models`. The Whisper runtime requires the [Microsoft Visual C++ Redistributable (x64)](https://learn.microsoft.com/en-us/cpp/windows/latest-supported-vc-redist#latest-supported-redistributable-version).

The transcript prefixes each line with its start and end time in the MP4. Clips Manager detects language per speech chunk and prefers English when the result is ambiguous. It transcribes speech in its detected language without translation or profanity filtering. Chunks that still look unreliable after a retry appear as `[Uncertain audio]` and are flagged in the job results. Timing, language probabilities, retries, and decode errors for the latest run are in `%APPDATA%\ClipsManager\transcription.log`.

For CPU or vocabulary tuning, create `%APPDATA%\ClipsManager\transcription_settings.json`. Any omitted settings use their defaults. For example, this enables Twitch vocabulary hints and sets an eight-thread decode.

```json
{
  "Threads": 8,
  "SpeechPaddingMs": 320,
  "RepetitionLimit": 5,
  "EmotePrompt": "KEKW, PogChamp, Pog, LUL, monkaS, Sadge, Copium, Kappa, PepeLaugh"
}
```

`Threads` accepts 1 through the available logical CPU count. `SpeechPaddingMs` accepts 0–1,000 and `RepetitionLimit` accepts 3–20. The optional English `EmotePrompt` accepts up to 256 characters and defaults to empty.

### Transcription tests

Run the deterministic checks with `dotnet run --project VideoTrayApp.Tests -- --transcription-only`. For a real-audio smoke test, use Windows PowerShell with FFmpeg on `PATH` and a cached multilingual Base model. The script creates MP4 fixtures from real English, French, and Spanish recordings, instrumental music, silence, and a synthesized Twitch vocabulary sample. The instrumental excerpt is [Carefree by Kevin MacLeod](https://incompetech.com/music/royalty-free/index.html?isrc=USUAN1400037), licensed under [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/).

```powershell
$fixtures = .\VideoTrayApp.Tests\MakeTranscriptionFixtures.ps1
$models = "$env:APPDATA\ClipsManager\models"
dotnet run --project VideoTrayApp.Tests -- --transcription-smoke $fixtures $models
dotnet run --project VideoTrayApp.Tests -- --transcription-benchmark (Join-Path $fixtures "english.mp4") $models
```

## Seek clips

Open **Find & clean → Seek clips** to search by creation date, duration, or both. This replaces the separate Find by date and Find by duration tools. Choose a directory and enable the filters you need; enabling both requires clips to satisfy both. Turn both off to browse all MP4 clips. Subfolders are optional and included by default; linked paths are excluded.

**Filter by creation date** uses an inclusive **From / Through** range in your local time zone. It reads the timestamp inside the MP4, which survives unchanged copying and renaming, and never substitutes filesystem dates. Editing or exporting can replace this timestamp, and some clips have none. Missing/unsupported dates are counted separately; **Also show clips with no embedded creation date** explicitly includes those files while still enforcing any enabled duration or FPS filter.

**Filter by duration** accepts **MM:SS:FF** (minutes, seconds, frames). Choose **Exact duration (nearest frame)**, **Within 5 seconds shorter or longer**, **Up to 5 seconds shorter**, or **Up to 5 seconds longer**. Ranges include their endpoints. **Interpret FF using** defaults to **Automatic (clip FPS)**, which interprets the frame field using each clip's actual frame rate. You can also choose or type a separate timecode frame rate. In Automatic mode, clips with unknown FPS can match whole-second timecodes (`FF = 00`); nonzero frames require a detected or explicitly chosen timecode rate.

**Clip FPS** defaults to **All frame rates**, including unusual rates and clips with unknown FPS. **Detect frame rates** fills the dropdown from the chosen directory; searches refresh these options too. Choose a detected rate such as **58** or **59.97**, or type a custom decimal value. This filter limits the actual clip frame rate independently of timecode interpretation. Detection reads MP4 video sample timing without reading media content; variable-rate clips use their average FPS, and rate filtering groups values to three decimal places. Unsupported or missing timing stays Unknown.

Choose **Show all matching clips** or **Pick one random clip**, then **Find clips**. **Find another random clip** avoids immediately repeating the previous clip when another match exists. Results show embedded creation dates, FPS, filename, folder and size, plus duration when its filter is enabled. You can sort, filter paths, open clips or folders, copy paths, and **Add to compilation**. Read errors and partial searches are reported separately from no matches. Searching supports cancellation and makes no clip changes.

In **Results**, click a row's **Select** cell, press Space, or use **Select all visible**. **Clear selection** also clears selections hidden by a filter. **Move selected…** lets you choose an existing isolation folder; **Delete selected…** sends selected clips to Windows Recycle Bin. Both prepare an exact-file confirmation, including selected rows hidden by filters. Only selected clips are hashed for review; files changed or replaced since lookup are rejected. Moves preserve filenames where possible and show fixed collision suffixes before confirmation, never overwriting existing files. Execution verifies the reviewed files and destinations again and attempts in-process rollback on cancellation or failure. Successful actions remove completed clips from the current results. Archive can archive surviving watched originals again if you remove their archived copies.

## Identify clip

Open **Find & clean → Identify clip**, select a single reference video, and choose the search folder. Subfolders are included; junctions and symbolic links are skipped. Clips match only when their full SHA-256 content hash and duration match the reference, regardless of filename.

Choose **Analyze / refresh preview**, then select matches in **Review files** using the **Select** cell, Space, **Select / unselect row**, or **Select all visible**. **Clear selection** clears hidden selections too. **Move selected…** chooses an existing isolation folder; **Delete selected…** sends selected matches to Windows Recycle Bin. Both confirm exact selected files, including selections hidden by filters, and remove completed matches from the results. The reference and its physical aliases are excluded. Moving preserves filenames and freezes any required collision suffixes in the confirmation; existing files are never overwritten. Incomplete scans block mutation. Reviewed actions verify files and hold the reference against modification, using in-process transaction recovery on failure/cancellation. Saved presets still fill configuration without running; move/recycle actions are chosen explicitly after selecting results.

## Remove duplicates

Open **Find & clean → Remove duplicates** and choose a folder. The scan includes subfolders and skips junctions and symbolic links. Clips are grouped only when file size, duration, and full SHA-256 content hash all match, even if shuffle/rename changed their filenames. Unique file sizes are skipped to avoid unnecessary hashing. Re-encoded or edited versions are not treated as exact copies.

Analyze shows **Keep** and **Recycle** paths using the first full path alphabetically as keeper. **Review and run** confirms exact paths. Incomplete scans block mutation. Both keeper and targets are verified again; reviewed cleanup stages removals and attempts transaction rollback on cancellation/failure. There is no permanent-delete fallback.

## Prepare Batch

Open **Batches → Prepare Batch** and configure the source, destination parent, selection and target minutes. Every run automatically shuffles the eligible source clips by renaming them before preparation, moves the selected batch, numbers only the incoming clips from shortest to longest while preserving existing starter filenames, then reshuffles the remaining source filenames. No separate manual shuffle is needed. Source shuffles exchange filenames within each folder, preserving folder layout and MP4 extension casing.

Analyze freezes both source filename mappings, the random selection, duplicate cleanup/refill, backup paths and target numbering without changing files. It resolves the highest numbered immediate `c_` folder, or the exact new batch folder. The review includes both source shuffles and exact destinations for incoming clips. Existing starter filenames are reserved and preserved. Execution verifies the reviewed source and starter inventories again. Destination copies are kept first during duplicate cleanup; otherwise the first source clip in the shuffled order is kept. Refills use that same order until no duplicates remain.

Prepare Batch moves selected clips without making copies or creating a `Backup` folder. Existing backups stay untouched. Only incoming MP4 clips receive numeric filenames (`1`, `2`, `3`, ...) from shortest to longest. Existing starter clips keep their filenames. All occupied numbers, including starter MP4 names, are skipped across extensions; MP4 extensions are preserved. Equal-duration incoming clips retain their shuffled order. Backup folders and unselected clips are excluded from duplicate cleanup. Selection settings control which source clips participate in both shuffles; Archives includes source subfolders. The last clip may take the batch past the requested duration. Cancellation or failure attempts to restore both source shuffles, target names and recycled clips. The source and its Backup folder cannot be used as the destination.

## Preparing compilation

Open **Batches → Preparing compilation**, choose a compilation folder, and **Lock in folder**. Create several independent sessions with **New session** and switch between them using the session selector. Each session retains its destination and optional watched source, and the active session is restored after restart. **Rename folder** changes the actual folder name and updates its saved path. **Forget session** removes only the session entry, retaining the folder and clips.

In **Session settings**, choose a separate **Watched source folder**, then **Watch this folder**. The **Watched clips** tab displays MP4 files directly inside that folder, including their durations. Arrivals, edits, renames and deletions refresh automatically while the workspace is open; unchanged clip selections survive refreshes. Filter the list, click **Select** or press Space, use **Select all visible**, and **Add selected clips**. Selections hidden by a filter are also included. Watching helps you choose clips; copying starts when you add them. Subfolders and linked paths are excluded. Each session remembers its own watched source.

Use the **Clips** field in **Session settings** and click **Browse clips…** to select one or more MP4 files from your computer and add them to the compilation. The watched folder is optional. You can also drop MP4 files onto the workspace or use **Add to compilation** from Seek clips or Identify clip results. The active session receives the selected clips. Sources stay in place; copies are read back and verified by size, duration and SHA-256. Every successful add shuffles all MP4 clips directly in the compilation folder into padded numeric filenames such as `0001.mp4`, preserving extensions and skipping occupied folder names. Existing clips participate in every shuffle. Non-video files and subfolders stay in place. A clip can be added more than once; each add makes another copy.

**Total duration** shows the combined playback length and clip count of the active compilation on every tab. The **Compilation** tab lists its current clips in filename order. Both the list and total refresh after additions and external folder changes. Unreadable files produce an explicitly partial total. Metadata scans run off the UI thread and reuse unchanged duration metadata. Unavailable watched folders remain saved and are retried automatically.

Compilation adds share the foreground operation controls and Activity history. Cancellation or failure attempts to restore the complete previous compilation and clean up owned temporary copies. Forced termination or power loss can leave pending files for inspection. Sessions are stored in `%APPDATA%/ClipsManager/compilation_sessions.json`.

## Save compilation state and check clips recency

Open **Batches → Save compilation state**. Choose the folder containing its individual MP4 clips, enter a compilation name (or use the folder name), choose **Publish date (local)**, then **Save compilation state**. Past and future publish dates are supported. You can also open it from the **Compilation** tab in Preparing compilation; the active folder is filled in automatically. Choose the individual source clips used in the compilation, rather than its single exported video. Subfolders are excluded by default; enable **Include subfolders** when needed.

Each explicit save appends a snapshot with the compilation name/folder, chosen publish date, original UTC save time, clip filenames, sizes and full SHA-256 content hashes to `%APPDATA%/ClipsManager/compilation_history.json`. The history is shared across all folders and sessions and survives app restarts and updates. Older version 1 logs use their original save time as the publish date. Adding clips or locking in a session does not record a publication automatically.

The **Saved compilations** tab lists names, publish dates, clip counts, folders and original save times. Select a row to **Change publish date**, **View saved clips**, or **Delete compilation…**. Date edits retain the snapshot and hashes. Deleting a record leaves clip files in place and removes that record's reservation. Records older than **30 × 24 hours after their publish date** are removed automatically at startup, hourly while the app is open and when history is used. The exact cutoff is retained, and future-dated records remain until 30 days after publication. Moving a publish date beyond retention expires the record immediately.

Before preparing another compilation, open **Find & clean → Check clips recency**, choose any candidate folder, and **Check clips recency**. Clips published within the preceding **30 × 24 hours**, including the exact cutoff, are flagged **RECENT**; future publications reserve their clips and show **SCHEDULED**. Renamed and relocated byte-identical copies still match. Results show the latest publish date and compilation; details include the saved folder, hash and number of matching records. The default view shows flagged clips only. Uncheck **Show only recent clips** to also see **No saved use**. Expired records are no longer available for matching. The Compilation tab also offers a shortcut to check its current folder.

Select flagged results (or **Select all visible**), then **Move selected…** to choose a destination folder or **Delete selected…** to send them to Windows Recycle Bin. Only explicitly selected matches are changed, including selected rows hidden by text filters. Review the exact files and destinations before confirming. Existing destination files are preserved with collision suffixes. File identities and hashes are checked again; cancellation or failure attempts rollback. Clip actions leave saved compilation records intact.

Saving and checking leave clip files in place and support cancellation through the foreground operation controls. Checking does not refresh publish dates; it may remove expired records. History changes are atomic; unreadable clips, cancellation or folder changes during hashing prevent an incomplete save. A partial check explicitly reports unreadable files/folders. Invalid or unsupported history blocks history operations without overwriting the log; repair or restore that file before continuing. Keep a backup of the JSON history with your clips if moving to another computer.

History starts when you begin saving compilations. **No saved use** means no match in this log, not proof that a clip was never published. Exact hashes detect unchanged copies; edited, trimmed or re-encoded versions have different hashes and are outside this check's scope.

## Best of the month

Open **Batches → Best of the month**, choose any source/archive directory and a separate output directory, then select a completed month. Current and future months are unavailable. **Analyze / refresh preview** shows every unique MP4 from that month, its original embedded creation date, exact copy destination, and the total playback duration. **Review and prepare batch** copies the reviewed clips into a new `best_of_yyyy-MM` folder, adding a suffix when a manual destination is occupied. Subfolders are included, exact content duplicates appear once, and clips are numbered shortest to longest. Originals stay in place. Copies are verified before the whole batch is published; cancellation or failure cleans up owned staging files. An interrupted process can leave a `.pending` staging folder for inspection.

Filtering uses only the creation timestamp inside the MP4, interpreted in your local time zone. Filesystem creation/modification times and archive import dates are never substituted. Missing embedded dates are counted and excluded; an unreadable/incomplete scan stops preparation. There is no rating-based selection: the batch contains all unique clips recorded in the month.

In **Settings → Best of the month**, enable automatic preparation and set the **Archive directory** and **Output directory**. Enabling starts with the previous completed month, checks while the app is running (including in the tray), and catches up missed months in order after restart. A month with no dated clips is recorded as checked without creating an empty folder. Keep Archive up to date before enabling; use the manual tool to regenerate a month after adding older clips. When using the app's active Archive destination, automatic preparation waits for its queued copies. Monthly notifications are enabled by default, can be toggled in this settings section, and include clip count and total playback duration. Results and errors remain in Activity; failed/cancelled runs retry after an hour. Completed batch manifests prevent duplicate automatic output after an interrupted settings save. Monthly settings and progress are saved in `%APPDATA%/ClipsManager/monthly_batch_settings.json`.

## Shuffle Batches

Open **Batches → Shuffle Batches**, choose your archive root, and set maximum minutes per batch. Analyze creates a fixed review without changing files or creating folders. **Review and run** uses that exact mapping. Every analysis pools MP4 files recursively, including existing batches and loose clips. `Backup` folders and links/junctions are excluded. Shuffling the archive root moves clips out of `YYYY-MM` and `Unknown date` folders. These folders are never reused for mixed batches. Choose a single month as the root to shuffle just that month.

All clips are randomized together, then packed into batches within the duration limit. Whole clips are kept intact; a clip longer than the limit gets its own folder, and some batches can be shorter. Existing immediate folders containing archive clips (and empty `batch_` folders) are reused in alphabetical order. New `batch_0001`, `batch_0002`, etc. folders are created when needed, skipping occupied names. Nested clips are placed directly into the batch folders. Unused folders and non-video files are kept. Within each batch, clips receive padded numeric filenames (`0001`, `0002`, ...) from shortest to longest, preserving their extensions and avoiding existing files and folders. Equal-duration clips retain their shuffled order. Sorting uses the durations already read during the scan.

This action moves and renames clips only: it does not remove duplicates, recycle clips, or create backups. It reads each duration once, without hashing or copying video content. Cancellation or errors reverse the moves and newly created folders; if another process prevents recovery, the error reports the problem and retains the affected files. Forced termination or power loss is outside this in-process rollback guarantee. Run it again after finishing the batches to remix the whole archive. **Manage presets...** can save the archive root and duration, including a default or right-click selection.

Duration tracking is paused during reshuffling and refreshed afterward. It replaces only duration marker files named like `90M30S.txt`, preserving other `.txt` files.

## Presets

Each workspace has visible **Apply preset**, **Save preset**, and **Manage presets** controls; right-click access remains available. **Settings → Presets** and the tray menu open the same manager. Use **Add preset**, **Edit**, **Duplicate**, **Rename**, **Delete**, and **Set as default**. **Always ask (Current)** opens normal configuration. Deleting a default restores Always ask. Settings are saved atomically in `%APPDATA%/ClipsManager/presets.json`; unavailable drives remain editable.

Saved presets can use the current working folder or a fixed target. A saved default fills the normal configuration without running. Analyze and the required exact-file confirmation remain explicit. Archive presets always run once; Seek duplications defaults to keeping A and recycling matching B copies, with individual overrides and a final confirmation.

The workspace context menu reloads its presets each time it opens. Choosing one fills configuration without changing the saved default or executing work. Empty menus state that no presets are saved.

Prepare Batch presets include a destination parent folder, a custom new batch folder name, duration and selection. Every preset automatically uses the highest numbered immediate `c_` subfolder (for example, `c_59` over `c_58`), keeping your unique starter clips and including their duration when refilling. The folder is discovered when you run the preset, so it does not need to exist when saving. No Main or create-folder checkbox is needed; target and destination parent may be the same folder. If no `c_` folder exists, a new folder is created automatically: leave the name blank for the next available `batch_1`, `batch_2`, etc., or enter your own name. Occupied custom names receive a numeric suffix. The confirmation shows the exact folder to use or create; if it disappears or becomes occupied after review, the run stops safely instead of switching destinations. Older presets automatically adopt this behavior. **Add random 30m archives** starts a preset with 30 minutes, recursive archive selection; choose your folders before saving it. Numbered MP4 selection uses top-level numbered MP4 files. AllVideos includes all top-level MP4 files; Archives also includes subfolders, excluding Backup, destination folders, and links. Every Prepare Batch preset automatically shuffles eligible source filenames before preparation and reshuffles the remaining source clips afterward. Only incoming clips are numbered shortest to longest, preserving existing starter filenames and skipping all occupied numbers. Older batch naming settings are superseded by this duration ordering. Prepare Batch ignores the backup setting in older presets.

Except for Archive and Seek duplications, reviewed workspace operations validate paths and attempt in-process rollback of moves, renames, staged removals, new backups and batch folders on failure/cancellation. Duplicate removals are staged until completion, then recycled with temporary recovery copies retained until recycling succeeds. Duration tracking pauses for foreground clip work and refreshes afterward. Locks, external replacements or changed paths can block recovery; results and Activity reveal retained files. Forced termination or power loss is outside this guarantee. Legacy compatibility adapters retain their older manual contracts. Archive retains completed verified copies; Seek duplications retains earlier successful recycling after cancellation.

## Rename & shuffle

Choose **Shuffle & Name**, **Name by 10s**, or **Shuffle Random** under **Rename & shuffle**. Configure the working/fixed folder and relevant start, padding, prefix or random-name length. Numbering advances by ten; it is not a duration filter. Analyze shows each original and proposed filename, preserving extensions. Random mappings remain fixed until you refresh the preview. Shuffle & Name numbers clips from shortest to longest; equal-duration clips retain their shuffled order. Its preview reads MP4 duration metadata and stops if a duration is unreadable. Preview and execution check file identity, size and timestamps without hashing video contents. Execution uses the reviewed mapping without rereading durations, so rename time does not scale with total video bytes. Execution rejects changed files and occupied destinations and attempts rollback on cancellation/failure.

## Activity, updates and recovery

The operation strip keeps progress and Cancel available across navigation; Archive has a separate persistent indicator. **Activity** retains at most 100 outcomes with exact context and recovery paths. Unfinished records restore as Interrupted. UI preferences are separate from presets, tracking and Archive settings; corrupt preferences retain a recovery copy.

**Settings → Updates** checks only on request. Installing an update downloads first, blocks conflicting foreground work, drains Archive and restarts through a hidden helper. Replacement failure restores the old executable when possible and writes `update_error.log` with backup details; the next launch exposes that log in Activity and Overview. The acceptance record lists the completed checks and remaining manual validation.

## Manual Build (Release .exe)

You need the .NET 10 SDK installed.

```powershell
# From the repo root
dotnet publish VideoTrayApp/VideoTrayApp.csproj -c Release
```

The portable single-file executable will be here:

```
VideoTrayApp/bin/Release/net10.0-windows/win-x64/publish/ClipsManager.exe
```

This `.exe` is self-contained (includes the .NET runtime). You can copy it anywhere and run it without installing anything else.

**Tips:**
- The file is ~110MB because it bundles the full runtime.
- Right-click the exe → Properties → Details to see version, etc.

## Releasing a New Version (Manual)

1. Update the version in `VideoTrayApp/VideoTrayApp.csproj`:
   ```xml
   <Version>1.0.2</Version>
   <AssemblyVersion>1.0.2.0</AssemblyVersion>
   <FileVersion>1.0.2.0</FileVersion>
   ```
2. Commit the change.
3. Tag and push:
   ```bash
   git tag v1.0.2
   git push origin v1.0.2
   ```
4. On GitHub, go to Releases → the new tag should appear (or create one manually and attach the exe).

## Automated Releases (Recommended)

This repo uses GitHub Actions to build and publish releases automatically.

### How to trigger an automated release

**Option A – Using Git tags (recommended)**

```bash
# Update version in .csproj if you want
git add .
git commit -m "chore: prepare v1.0.2"
git tag v1.0.2
git push origin main --tags
```

Pushing the `v*` tag will:
- Build a clean Release `VideoTrayApp-1.0.2.exe`
- Create a GitHub Release
- Attach the executable

**Option B – Manual trigger**

1. Go to your repo on GitHub → **Actions** tab
2. Select **"Build and Release"** workflow
3. Click **"Run workflow"**
4. (Optional) Enter the version (e.g. `1.0.2`)
5. Run it

After it finishes, the Release will appear under **Releases** and the exe will be attached.

### Workflow file

See `.github/workflows/release.yml`

## Notes

- The app uses `PublishSingleFile` + `SelfContained` so one exe works on any Windows 10/11 machine (x64).
- No .NET runtime needs to be pre-installed on the target computer.
- The tray app hides itself and lives in the notification area.

## Development

```powershell
dotnet build
# or run the project
dotnet run --project VideoTrayApp
```

Run the clip operations, folder tracking and settings integration checks (uses disposable generated clips):

```powershell
dotnet run --project VideoTrayApp.Tests -c Release
```
