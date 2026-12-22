"""Server settings (명세서 9장). Values come from environment variables or server/.env.

Every number the server uses lives here, not in code.
"""
from __future__ import annotations

from functools import cached_property
from pathlib import Path
from typing import Literal

from pydantic import Field
from pydantic_settings import BaseSettings, SettingsConfigDict

SERVER_DIR = Path(__file__).resolve().parents[1]
REPO_DIR = SERVER_DIR.parent
CONFIG_DIR = REPO_DIR / "unity" / "Assets" / "FireDrill" / "Config"


CANCEL_REASON_MAX = 32


class Settings(BaseSettings):
    model_config = SettingsConfigDict(
        env_file=SERVER_DIR / ".env", env_file_encoding="utf-8", extra="ignore",
    )

    anthropic_api_key: str = ""
    llm_mode: Literal["claude", "fake", "off"] = "fake"
    # "device:token,device:token". A token authorises REST calls; the WebSocket also
    # checks that the token belongs to the device in the path.
    device_tokens: str = "pc-01:dev-token-change-me"
    # Relative sqlite paths resolve against server/, not the current directory.
    database_url: str = "sqlite:///./firedrill.db"

    npc_model: str = "claude-haiku-5-5"
    npc_effort: Literal["low", "medium", "high"] = "low"
    npc_max_tokens: int = 2048
    npc_timeout_s: float = 3.0

    report_model: str = "claude-sonnet-5-5"
    report_effort: Literal["low", "medium", "high"] = "medium"
    report_max_tokens: int = 8000
    report_timeout_s: float = 10.0

    runs_stale_s: float = Field(default=60, gt=0, allow_inf_nan=False)
    runs_reap_interval_s: float = Field(default=5, gt=0, allow_inf_nan=False)
    runs_activity_flush_s: float = Field(default=10, gt=0, allow_inf_nan=False)

    ws_ping_interval_s: float = 2.0

    config_dir: Path = CONFIG_DIR
    prompts_dir: Path = SERVER_DIR / "prompts"
    static_dir: Path = SERVER_DIR / "app" / "static"

    contracts_tools_dir: Path = REPO_DIR / "contracts" / "tools"
    maps_dir: Path = SERVER_DIR / "data" / "maps"
    maps_scenario_template_path: Path | None = None
    maps_edge_zone_snap_m: float = 0.30
    maps_zone_overlap_m2: float = 0.01
    maps_max_bundle_bytes: int = 5 * 1024 * 1024
    maps_max_file_bytes: int = 5 * 1024 * 1024
    maps_max_files: int = 10
    maps_max_scan_bytes: int = 50 * 1024 * 1024
    maps_multipart_overhead_bytes: int = 64 * 1024
    scan: dict = dict(min_confidence="medium", corner_merge_m=0.10, door_merge_m=0.30,
                      door_merge_deg=15, zone_probe_m=0.30, zone_gap_m=0.30, guide_corridor_segment_m=10)
    editor: dict = dict(anchor_level_tol_m=0.03, corner_angle_min_deg=60, corner_angle_max_deg=120,
                        default_ceiling_h_m=2.4, handle_height_m=0.95, handle_inset_m=0.07,
                        corridor_split_len_m=8, exit_zone_depth_m=1.5, snap_m=0.15, coord_decimals=4, validate_debounce_ms=600,
                        object_default_y_m={}, object_movable={})

    @cached_property
    def alignment(self):
        import json
        import logging

        data = json.loads((self.config_dir / "mobile_runtime.json").read_text(encoding="utf8"))["alignment"]
        if "min_baseline_m" not in data:
            raise ValueError("missing alignment.min_baseline_m")
        if "min_anchor_to_door_m" not in data:
            if self.config_dir != CONFIG_DIR:
                raise ValueError("missing alignment.min_anchor_to_door_m")
            # Compatibility for the bundled mobile config until L4 adds the key (L1 §5.6).
            logging.warning("missing alignment.min_anchor_to_door_m, using L1 default")
            data["min_anchor_to_door_m"] = 1.0
        return data

    @cached_property
    def tokens(self) -> dict[str, str]:
        """token -> device_id"""
        out: dict[str, str] = {}
        for pair in self.device_tokens.split(","):
            pair = pair.strip()
            if not pair:
                continue
            device, sep, token = pair.partition(":")
            if not sep or not device.strip() or not token.strip():
                raise ValueError(f"DEVICE_TOKENS entry must be device:token, got {pair!r}")
            out[token.strip()] = device.strip()
        return out

    @property
    def effective_llm_mode(self) -> Literal["claude", "fake", "off"]:
        """claude without a key behaves as off (fallback responses only)."""
        if self.llm_mode == "claude" and not self.anthropic_api_key:
            return "off"
        return self.llm_mode

    @property
    def resolved_database_url(self) -> str:
        prefix = "sqlite:///"
        url = self.database_url
        if url.startswith(prefix) and not url.startswith(prefix + "/") and url != "sqlite://":
            rel = url[len(prefix):]
            if rel and rel != ":memory:" and not Path(rel).is_absolute():
                return prefix + (SERVER_DIR / rel).resolve().as_posix()
        return url
