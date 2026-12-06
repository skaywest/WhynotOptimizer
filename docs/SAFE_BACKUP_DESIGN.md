# Safe backup foundation

The current backup implementation is a storage and validation layer only.

## What it does

- Stores a versioned JSON manifest in a `.wno-backup` file.
- Captures the original value as data supplied by a future caller.
- Computes SHA-256 over the exact serialized payload and verifies it when reading.
- Writes to a temporary file in the destination directory, flushes it to disk, then atomically renames it into place.
- Rejects unsupported versions, malformed manifests, duplicate entry IDs, oversized files and failed integrity checks.

## What it does not do

- It does not read or write the Windows Registry.
- It does not change services, scheduled tasks, power plans, boot settings or network settings.
- It does not apply or restore any tweak.
- SHA-256 detects accidental damage or modification; it is not a digital signature and does not prove who created a backup.

## Required before any future system-changing feature

1. Read and capture the exact original value.
2. Persist and verify the backup successfully.
3. Ask for explicit user confirmation.
4. Apply only the single reviewed change.
5. Read the setting back and verify the result.
6. Restore only from a validated backup, with a preview and confirmation.
7. Record success or failure in an audit log.

No tweak execution should be added until rollback behavior is implemented and tested independently.
