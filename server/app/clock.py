"""Server UTC timestamps and process-local monotonic nanoseconds."""
import time
from datetime import datetime, timedelta, timezone


class Clock:
    def now(self):
        return datetime.now(timezone.utc)

    def mono(self):
        return time.perf_counter_ns()


class FakeClock(Clock):
    def __init__(self, start=None):
        self.start = start or super().now()
        self.elapsed = timedelta()

    def now(self):
        return self.start + self.elapsed

    def mono(self):
        return self.elapsed // timedelta(microseconds=1) * 1000

    def advance(self, seconds):
        self.elapsed += timedelta(seconds=seconds)
