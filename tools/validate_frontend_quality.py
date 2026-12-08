from __future__ import annotations

import json
import re
import xml.etree.ElementTree as ET
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
POLICY = ROOT / "docs" / "testing" / "frontend-quality-policy.json"
XAML_KEY = "{http://schemas.microsoft.com/winfx/2006/xaml}Key"
ARABIC = re.compile(r"[\u0600-\u06ff]")


def fail(errors: list[str]) -> None:
    print("frontend-quality-validation: FAILED")
    for error in errors:
        print(f" - {error}")
    raise SystemExit(1)


def resource_catalog(path: Path) -> dict[str, str]:
    root = ET.parse(path).getroot()
    values: dict[str, str] = {}
    for element in root:
        key = element.attrib.get(XAML_KEY)
        if not key:
            continue
        value = "".join(element.itertext()).strip()
        if key in values:
            raise ValueError(f"duplicate resource key {key!r} in {path}")
        values[key] = value
    return values


def main() -> None:
    policy = json.loads(POLICY.read_text(encoding="utf-8"))
    errors: list[str] = []

    for entry in policy["view_models"]:
        source = ROOT / entry["source"]
        test = ROOT / entry["test"]
        if not source.is_file():
            errors.append(f"missing ViewModel source: {entry['source']}")
            continue
        if not test.is_file():
            errors.append(f"missing ViewModel test file: {entry['test']}")
            continue
        source_text = source.read_text(encoding="utf-8")
        test_text = test.read_text(encoding="utf-8")
        class_name = entry["class"]
        if not re.search(rf"\bclass\s+{re.escape(class_name)}\b", source_text):
            errors.append(f"{class_name} source declaration not found")
        if not re.search(rf"\bclass\s+{re.escape(class_name)}Tests\b", test_text):
            errors.append(f"{class_name} test class not found in {entry['test']}")
        if "[Fact]" not in test_text and "[Theory]" not in test_text:
            errors.append(f"{class_name} has no executable Fact/Theory")

    navigation = policy["navigation"]
    nav_test = (ROOT / navigation["test"]).read_text(encoding="utf-8")
    for test_name in navigation["required_tests"]:
        if not re.search(rf"\b{re.escape(test_name)}\s*\(", nav_test):
            errors.append(f"required navigation failure/behavior test missing: {test_name}")

    localization = policy["localization"]
    catalogs: dict[str, dict[str, str]] = {}
    for culture, relative in localization["catalogs"].items():
        path = ROOT / relative
        if not path.is_file():
            errors.append(f"missing localization catalog for {culture}: {relative}")
            continue
        try:
            catalogs[culture] = resource_catalog(path)
        except (ET.ParseError, ValueError) as exception:
            errors.append(f"invalid localization catalog {culture}: {exception}")

    required = set(localization["required_keys"])
    if catalogs:
        reference_keys = set(next(iter(catalogs.values())).keys())
        for culture, values in catalogs.items():
            keys = set(values)
            missing = sorted(required - keys)
            parity = sorted(reference_keys ^ keys)
            blanks = sorted(key for key, value in values.items() if not value.strip())
            if missing:
                errors.append(f"{culture} missing required keys: {', '.join(missing)}")
            if parity:
                errors.append(f"{culture} resource-key parity mismatch: {', '.join(parity)}")
            if blanks:
                errors.append(f"{culture} blank resource values: {', '.join(blanks)}")

        arabic = catalogs.get("ar-JO", {})
        localized_values = [value for key, value in arabic.items() if key != "ShellAppName"]
        if localized_values and not all(ARABIC.search(value) for value in localized_values):
            errors.append("ar-JO shell resources must contain Arabic text for every localized shell value")

    consumer = (ROOT / localization["consumer"]).read_text(encoding="utf-8")
    for key in required:
        if f"DynamicResource {key}" not in consumer:
            errors.append(f"shell resource is not consumed by MainWindow: {key}")

    if errors:
        fail(errors)

    print(
        "frontend-quality-validation: PASS "
        f"(viewmodels={len(policy['view_models'])}; "
        f"navigation_tests={len(navigation['required_tests'])}; "
        f"cultures={len(catalogs)}; resource_keys={len(required)})"
    )


if __name__ == "__main__":
    main()
