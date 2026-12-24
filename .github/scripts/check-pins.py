# SPDX-License-Identifier: MIT
"""Prüft, dass die fremden Bausteine der CI festgenagelt sind.

- Jede „uses:“-Zeile in .github/workflows/*.yml nennt einen vollen Commit (40 Hexziffern) und dahinter die Version als
  Kommentar („uses: actions/checkout@<commit> # v7.0.1“). Ein Tag wie „v7“ lässt sich nachträglich umsetzen, und in einem
  Job mit Schreibrechten oder Signatur liefe dann fremder Code. Den Kommentar liest und pflegt Dependabot.
- Die Images in packaging/zxing/versions.env haben einen Digest (@sha256:…).
Eigene Actions (./…) sind ausgenommen. Exitcode 0 ohne Fehler, sonst 1.
"""
import glob
import re
import sys

USES = re.compile(r'^\s*(?:-\s+)?["\']?uses["\']?\s*:\s*(.*?)\s*$')
PINNED = re.compile(r'[\w.-]+/[\w./-]+@[0-9a-f]{40}\s+#\s*v\d+(\.\d+)*$')
IMAGE = re.compile(r'\S+@sha256:[0-9a-f]{64}$')


def main():
    for stream in (sys.stdout, sys.stderr):
        stream.reconfigure(encoding='utf-8')
    problems, count = [], 0
    for path in sorted(glob.glob('.github/workflows/*.yml') + glob.glob('.github/workflows/*.yaml')):
        with open(path, encoding='utf-8') as f:
            for number, line in enumerate(f, 1):
                match = USES.match(line)
                if not match or match[1].startswith('./'):
                    continue
                count += 1
                if not PINNED.match(match[1]):
                    problems.append(f'{path}:{number}: „{match[1]}“ – erwartet <action>@<voller Commit> # v<Version>')

    env = 'packaging/zxing/versions.env'
    with open(env, encoding='utf-8') as f:
        images = [line.strip().split('=', 1) for line in f if line.startswith('MANYLINUX_')]
    problems += [f'{env}: {name} ohne Digest (@sha256:…)' for name, image in images if not IMAGE.match(image)]

    # Nichts gefunden hieße, die Prüfung prüfte nichts (Ordner umbenannt, falsches Arbeitsverzeichnis)
    if not count or not images:
        problems.append(f'{count} Actions und {len(images)} Images gefunden – Arbeitsverzeichnis falsch?')
    for problem in problems:
        print('FEHLER: ' + problem, file=sys.stderr)
    if not problems:
        print(f'{count} Actions und {len(images)} Images festgenagelt')
    return 1 if problems else 0


if __name__ == '__main__':
    sys.exit(main())
