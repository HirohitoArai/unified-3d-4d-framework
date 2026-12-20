#!/usr/bin/env python3
"""Validation (negative-case) tests for the C# Plex v2 implementation.

Builds and runs validation-tests/ (a small C# harness linked against
PlexV2.cs) covering truncated files, bad lengths, CRC corruption,
missing/duplicate/coexisting chunks, out-of-range indices, bad
dimensions, count mismatches, non-finite values, zero normals,
overflow-sized counts/lengths, unsupported major versions, and the
writer-side checks. Positive boundary controls are included.
(run_validation_tests.py is the Python implementation's counterpart.)

Run from this directory:  python3 run_cs_validation_tests.py
"""
import os
import subprocess
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
DOTNET = os.environ.get("DOTNET", "dotnet")


def main():
    proc = subprocess.run(
        [DOTNET, "run", "--project",
         os.path.join(HERE, "validation-tests"), "-v", "q", "--nologo"],
        cwd=HERE)
    return proc.returncode


if __name__ == "__main__":
    sys.exit(main())
