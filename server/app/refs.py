"""Load only repository contracts, including local JSON Schema references."""
import importlib.util
import json

from jsonschema import Draft202012Validator
from referencing import Registry, Resource


def load_tools(directory):
    def load(name):
        spec = importlib.util.spec_from_file_location(name, directory / f"{name}.py")
        module = importlib.util.module_from_spec(spec)
        spec.loader.exec_module(module)
        return module

    return load("ref_floor_map"), load("ref_eval")


def bundle_validator(directory):
    schemas = {}
    for name in ("map_bundle", "floor_map", "scenario", "zone_graph"):
        path = directory / f"{name}.schema.json"
        schemas[path.name] = json.loads(path.read_text(encoding="utf8"))
    registry = Registry().with_resources(
        (key, Resource.from_contents(value)) for key, value in schemas.items())
    return Draft202012Validator(schemas["map_bundle.schema.json"], registry=registry)

