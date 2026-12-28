# TRIPLE.A Data Paths Documentation

## Primary Data Location
**All user data is stored in:** `%LocalAppData%\TripleA_UserData\`

### Paths:
- **Database:** `%LocalAppData%\TripleA_UserData\database.db`
- **Backup:** `%LocalAppData%\TripleA_UserData\Backup\`
- **Logs:** `%LocalAppData%\TripleA_UserData\Logs\`
- **Client Files:** `%LocalAppData%\TripleA_UserData\ClientFiles\`
- **Contracts:** `%LocalAppData%\TripleA_UserData\Contracts\`

## Secondary Data Locations (Roaming)
**AI and Settings data is stored in:** `%AppData%\TripleA\`

### Paths:
- **AI Cache:** `%AppData%\TripleA\models_cache.json`
- **AI Examples:** `%AppData%\TripleA\examples.json`
- **Chat History:** `%AppData%\TripleA\chat-history.json`
- **Chats List:** `%AppData%\TripleA\chats-list.json`
- **Theme Preference:** `%AppData%\TripleA\theme-preference.txt`
- **AI Errors Log:** `%AppData%\TripleA\ai-errors.log`
- **Update Settings:** `%AppData%\TripleA\update-settings.json`
- **Update Log:** `%AppData%\TripleA\update-log.txt`

## Legacy Data Locations (For Migration)
**Old paths for automatic migration:**

### Old LocalAppData:
- **Old Database:** `%LocalAppData%\TRIPLE.A\database.db` (migrated to TripleA_UserData)
- **Old Backup:** `%LocalAppData%\TRIPLE.A\Backup\` (migrated to TripleA_UserData)
- **Old Logs:** `%LocalAppData%\TRIPLE.A\Logs\` (migrated to TripleA_UserData)

### Old ApplicationData:
- **Old Database:** `%AppData%\SimpleAccountingApp\database.db` (migrated to TripleA_UserData)

## Additional Paths (User-Selected or Legacy)
These paths are NOT automatically migrated and are used as-is:

### Settings (Legacy):
- **Settings:** `%AppData%\SimpleAccountingApp\settings.json`
- **Settings (New):** `%AppData%\SimpleAccountingAppNew\appsettings.json`

### Employee Data:
- **Employee Photos:** `%AppData%\SimpleAccountingApp\EmployeePhotos\`
- **Employee Files:** `%AppData%\SimpleAccountingApp\EmployeeFiles\`

### Logo Data:
- **Logos:** `%AppData%\SimpleAccountingAppNew\Logos\`

### Documents (User-Selected):
- **Contracts:** `%MyDocuments%\SimpleAccountingApp\Contracts\` (or user-selected)
- **Client Files:** `%MyDocuments%\SimpleAccountingAppClientFiles\` (or user-selected)

### Cloud Sync:
- **Local Backup:** `%MyDocuments%\AccountingAppBackups\`
- **Cloud Sync:** `%MyDocuments%\AccountingAppCloudSync\`
- **Google Drive:** `%MyDocuments%\Google Drive\AccountingAppBackups\`
- **Dropbox:** `%MyDocuments%\Dropbox\AccountingAppBackups\`

## Install Location (custom WPF installer; Velopack archived)
**Program files are installed in:** `%LocalAppData%\Programs\TRIPLE.A\`
(per-user, no admin; built by `release.ps1` from `Installer/`)

This directory is replaced during updates and does NOT contain user data
(`%LocalAppData%\TripleA_UserData`). The old Velopack location
`%LocalAppData%\TripleAApp\current\` is historical only.

## Migration Logic
The application automatically migrates data from old paths to new paths on first run:
1. If old database exists in `%LocalAppData%\TRIPLE.A\` or `%AppData%\SimpleAccountingApp\`, it is copied to `%LocalAppData%\TripleA_UserData\`
2. The old database is kept for safety
3. WAL and SHM files are copied with the database
4. Hash verification ensures data integrity
5. If both old and new databases exist, the new one is used with a warning logged

## Backup Coverage
The backup system now includes:
- SQLite database
- Employee photos
- Employee files
- Logos
- Contracts
- Client files

All attachments are included in the `.abk` backup files for complete data recovery.
