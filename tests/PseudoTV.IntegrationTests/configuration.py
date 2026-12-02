"""Verify revision races and stored state readback on an isolated lineup."""

from concurrent.futures import ThreadPoolExecutor
from threading import Barrier
from urllib.error import HTTPError
import sys

from smoke import api, request


if len(sys.argv) == 4:
    expected = int(sys.argv[3])
    actual = api("PseudoTV/Configuration")
    assert actual["Revision"] == expected and actual["Channels"], (expected, actual["Revision"])
    print("PASS Reloaded previous complete lineup revision after primary corruption.")
    raise SystemExit

original = api("PseudoTV/Configuration")
barrier = Barrier(2)


def save(_):
    barrier.wait(timeout=10)
    try:
        with request("PseudoTV/Configuration", "PUT", original) as response:
            return response.status
    except HTTPError as error:
        return error.code


with ThreadPoolExecutor(max_workers=2) as writers:
    results = sorted(writers.map(save, range(2)))

assert results == [200, 409], results
updated = api("PseudoTV/Configuration")
assert updated["Revision"] == original["Revision"] + 1
assert updated["Channels"] == original["Channels"]
print("PASS Concurrent writes produced one accepted revision and one conflict.")
