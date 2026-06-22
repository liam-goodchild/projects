from __future__ import annotations

import time
from typing import Any

import httpx

from bcrime.config import HTTP_RETRIES, HTTP_TIMEOUT_SECONDS

TRANSIENT_STATUS_CODES = {429, 500, 502, 503, 504}


class HttpClient:
    def __init__(self, timeout: float = HTTP_TIMEOUT_SECONDS, retries: int = HTTP_RETRIES) -> None:
        self._client = httpx.Client(
            timeout=timeout,
            follow_redirects=True,
            headers={
                "User-Agent": (
                    "b-postcode-crime-analysis/0.1 (https://example.local; local research)"
                )
            },
        )
        self._retries = retries

    def get_json(self, url: str, *, params: dict[str, Any] | None = None) -> Any:
        response = self._get(url, params=params)
        return response.json()

    def get_text(self, url: str, *, params: dict[str, Any] | None = None) -> str:
        response = self._get(url, params=params)
        return response.text

    def _get(self, url: str, *, params: dict[str, Any] | None = None) -> httpx.Response:
        last_error: Exception | None = None
        for attempt in range(1, self._retries + 1):
            try:
                response = self._client.get(url, params=params)
                if response.status_code in TRANSIENT_STATUS_CODES and attempt < self._retries:
                    time.sleep(0.5 * attempt)
                    continue
                response.raise_for_status()
                return response
            except (httpx.TimeoutException, httpx.TransportError, httpx.HTTPStatusError) as exc:
                last_error = exc
                if attempt < self._retries:
                    time.sleep(0.5 * attempt)
                    continue
                raise
        assert last_error is not None
        raise last_error

    def close(self) -> None:
        self._client.close()

    def __enter__(self) -> HttpClient:
        return self

    def __exit__(self, *_: object) -> None:
        self.close()
