"""Overlay settings and hunt history on disk: written only when they change, and never left half written."""
from __future__ import annotations

import json
import logging
import os
from pathlib import Path
import threading
from typing import Any

log = logging.getLogger("norn")


class ConfigStore:
    def __init__(self, path: Path, indent: int | None = 2):
        self.path = path
        self.indent = indent
        self._written = ""
        self._lock = threading.Lock()

    def load(self) -> dict[str, Any]:
        try:
            text = self.path.read_text(encoding="utf-8")
        except FileNotFoundError:
            return {}
        except (OSError, UnicodeDecodeError) as exc:
            return self._set_aside(exc)
        try:
            saved = json.loads(text)
            if not isinstance(saved, dict):
                raise ValueError("not a settings object")
        except ValueError as exc:
            return self._set_aside(exc)
        self._written = text
        return saved

    def _set_aside(self, exc: Exception) -> dict[str, Any]:
        """Keeps the unreadable file for a manual rescue, since the next save would overwrite it."""
        spare = self.path.with_suffix(".damaged.json")
        log.error("%s could not be read (%s). Starting afresh; the old file is %s", self.path.name, exc, spare.name)
        try:
            os.replace(self.path, spare)
        except OSError:
            log.exception("The damaged file could not be set aside")
        return {}

    def save(self, values: dict[str, Any]) -> bool:
        text = json.dumps(values, indent=self.indent)
        with self._lock:
            if text == self._written:
                return False
            draft = self.path.with_suffix(".tmp")
            try:
                with open(draft, "w", encoding="utf-8") as f:
                    f.write(text)
                    f.flush()
                    os.fsync(f.fileno())
                os.replace(draft, self.path)
            except OSError:
                log.exception("%s could not be saved", self.path.name)
                return False
            self._written = text
            return True
