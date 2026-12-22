import json

from app.settings import REPO_DIR, Settings


def settings(tmp_path, **kwargs):
    return Settings(_env_file=None, database_url=f"sqlite:///{(tmp_path / 'maps.db').as_posix()}",
                    device_tokens="test:token", maps_dir=tmp_path / "maps", llm_mode="fake", **kwargs)


def bundle():
    def load(path):
        return json.loads((REPO_DIR / path).read_text(encoding="utf8"))

    return dict(schema_version=1, name="본관 3층", files=[],
                floor_map=load("contracts/examples/floor_map.demo_3f.json"),
                scenarios=[load("unity/Assets/FireDrill/Config/scenario.json")])


def upload(client, data, photos=()):
    parts = [("bundle", (None, json.dumps(data, ensure_ascii=False), "application/json"))]
    parts.extend(("files", pair) for pair in photos)
    return client.post("/maps", files=parts)

