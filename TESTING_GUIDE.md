# TRIPLE.A Windows Sandbox Testing Guide

## Preparation

1. **Copy Release Files:**
   - Copy the entire `Releases` folder to a USB drive or network share accessible from Windows Sandbox

2. **Launch Windows Sandbox:**
   ```powershell
   WindowsSandbox
   ```

## Test 1: Install Version 1.0.0

1. **Copy files to Sandbox:**
   - Copy `Releases` folder to Desktop in Sandbox

2. **Install Version 1.0.0:**
   - Run `TripleAApp-win-Setup.exe` from the `Releases` folder
   - Complete installation
   - Launch the application from Desktop shortcut

3. **Create Test Data:**
   - Login to the application
   - Create a test client
   - Create a test transaction
   - Close the application

4. **Verify Data Location:**
   - Open File Explorer
   - Navigate to `%LocalAppData%\TripleA_UserData\`
   - Verify: `database.db` exists and has data
   - Navigate to `%AppData%\TripleA\`
   - Verify: AI cache files exist (if AI was used)

5. **Mark Files for Verification:**
   ```powershell
   # In Sandbox PowerShell
   echo "TEST_MARKER_1.0.0" > "$env:LocalAppData\TripleA_UserData\test_marker.txt"
   echo "TEST_MARKER_1.0.0" > "$env:AppData\TripleA\test_marker.txt"
   ```

## Test 2: Update to Version 1.0.1

1. **Update the Application:**
   - Run `TripleAApp-win-Setup.exe` from the `Releases` folder again
   - It should detect the existing installation and offer an update
   - Complete the update

2. **Verify Data Survival:**
   - Launch the application
   - Verify the test client and transaction still exist
   - Close the application

3. **Verify Markers Still Exist:**
   ```powershell
   # In Sandbox PowerShell
   Test-Path "$env:LocalAppData\TripleA_UserData\test_marker.txt"  # Should be True
   Test-Path "$env:AppData\TripleA\test_marker.txt"  # Should be True
   Get-Content "$env:LocalAppData\TripleA_UserData\test_marker.txt"  # Should be TEST_MARKER_1.0.0
   ```

## Test 3: Uninstall

1. **Uninstall the Application:**
   - Open Settings → Apps → Installed Apps
   - Find "TRIPLE.A" or "TripleAApp"
   - Click Uninstall
   - Complete uninstallation

2. **Verify Data Survival After Uninstall:**
   ```powershell
   # In Sandbox PowerShell
   Test-Path "$env:LocalAppData\TripleA_UserData\database.db"  # Should be True
   Test-Path "$env:LocalAppData\TripleA_UserData\test_marker.txt"  # Should be True
   Test-Path "$env:AppData\TripleA\test_marker.txt"  # Should be True
   ```

3. **Verify Installation Directory Deleted:**
   ```powershell
   # In Sandbox PowerShell
   Test-Path "$env:LocalAppData\TripleAApp"  # Should be False (install root should be deleted)
   ```

## Test 4: Reinstall and Verify Migration

1. **Reinstall Version 1.0.0:**
   - Run `TripleAApp-win-Setup.exe` again
   - Complete installation

2. **Verify Old Data Migration:**
   - Launch the application
   - Verify the test client and transaction from previous tests still exist
   - This proves the migration from old location to new location works

## Expected Results

✅ **Install:** Application installs successfully
✅ **Data Location:** All user data in `%LocalAppData%\TripleA_UserData\` and `%AppData%\TripleA\`
✅ **Update:** Data survives update from 1.0.0 to 1.0.1
✅ **Uninstall:** User data survives uninstall
✅ **Reinstall:** Old data is preserved after reinstall

## Troubleshooting

If the application fails to start:
- Check Event Viewer for crash logs
- Verify the self-contained installer was used (custom WPF installer in Installer/, per-user %LocalAppData%\Programs\TRIPLE.A, no admin; Velopack/Inno are archived)
- Check `%LocalAppData%\TripleA_UserData\Logs\` for application logs

If data is missing after update:
- Check that `TripleA_UserData` folder was not deleted
- Verify migration logic executed correctly
- Check logs for migration errors

If data is missing after uninstall:
- This is a CRITICAL BUG - the uninstaller is deleting user data
- File an immediate bug report
