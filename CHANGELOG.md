# Changelog

## v1.1.4

- Track camera app permissions separately from physical camera device state.
- Preserve disabled camera IDs and diagnostic details when Windows cannot restore a device; add a retry path and verify the device state after enabling.
- Preserve original registry values before changes and report state-save failures without proceeding with untracked camera changes.
- Improve camera status, activity log details, state migration, and restore troubleshooting guidance.
- Add regression coverage for USB instance IDs, partial restore, retry behavior, and persistence failures.

## v1.1.3

- Prevent registry changes when the original value could not be backed up.
- Refresh the Windows startup entry when the executable moves.

