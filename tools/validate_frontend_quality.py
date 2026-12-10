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
            errors.append(
                f"required navigation failure/behavior test missing: {test_name}")

    localization = policy["localization"]
    catalogs: dict[str, dict[str, str]] = {}
    for culture, relative in localization["catalogs"].items():
        path = ROOT / relative
        if not path.is_file():
            errors.append(
                f"missing localization catalog for {culture}: {relative}")
            continue
        try:
            catalogs[culture] = resource_catalog(path)
        except (ET.ParseError, ValueError) as exception:
            errors.append(f"invalid localization catalog {culture}: {exception}")

    supported = localization["supported_cultures"]
    if set(supported) != set(localization["catalogs"]):
        errors.append(
            "supported localization cultures must exactly match catalog cultures")

    default_culture = localization["default_culture"]
    if default_culture not in supported:
        errors.append("default localization culture is not supported")

    required = set(localization["required_keys"])
    if catalogs:
        reference_keys = set(next(iter(catalogs.values())).keys())
        for culture, values in catalogs.items():
            keys = set(values)
            missing = sorted(required - keys)
            parity = sorted(reference_keys ^ keys)
            blanks = sorted(
                key for key, value in values.items() if not value.strip())
            if missing:
                errors.append(
                    f"{culture} missing required keys: {', '.join(missing)}")
            if parity:
                errors.append(
                    f"{culture} resource-key parity mismatch: {', '.join(parity)}")
            if blanks:
                errors.append(
                    f"{culture} blank resource values: {', '.join(blanks)}")

        arabic = catalogs.get("ar-JO", {})
        localized_values = [
            value for key, value in arabic.items() if key != "ShellAppName"
        ]
        if localized_values and not all(
                ARABIC.search(value) for value in localized_values):
            errors.append(
                "ar-JO shell resources must contain Arabic text "
                "for every localized shell value")

    consumer_path = ROOT / localization["consumer"]
    consumer = consumer_path.read_text(encoding="utf-8")
    for key in required:
        if f"DynamicResource {key}" not in consumer:
            errors.append(
                f"shell resource is not consumed by MainWindow: {key}")

    if 'FlowDirection="{Binding LayoutDirection}"' not in consumer:
        errors.append(
            "MainWindow must bind FlowDirection to the shared localization state")
    if 'Command="{Binding SetCultureCommand}"' not in consumer:
        errors.append(
            "MainWindow must expose the shared runtime culture switch command")

    runtime_service_path = ROOT / localization["runtime_service"]
    runtime_test_path = ROOT / localization["runtime_service_test"]
    runtime_consumer_path = ROOT / localization["runtime_consumer"]

    if not runtime_service_path.is_file():
        errors.append(
            f"missing localization runtime service: "
            f"{localization['runtime_service']}")
    else:
        runtime_service = runtime_service_path.read_text(encoding="utf-8")
        for culture in supported:
            if culture not in runtime_service:
                errors.append(
                    f"runtime localization service does not declare {culture}")
        for required_symbol in [
                "CultureChanged",
                "GetResourceDictionaryPath",
                "GetFlowDirection"]:
            if required_symbol not in runtime_service:
                errors.append(
                    f"runtime localization service missing {required_symbol}")

    if not runtime_test_path.is_file():
        errors.append(
            f"missing localization runtime test: "
            f"{localization['runtime_service_test']}")
    else:
        runtime_test = runtime_test_path.read_text(encoding="utf-8")
        if not re.search(r"\bclass\s+LocalizationServiceTests\b", runtime_test):
            errors.append("LocalizationServiceTests declaration not found")
        if "[Fact]" not in runtime_test:
            errors.append("LocalizationServiceTests has no executable Fact")

    if not runtime_consumer_path.is_file():
        errors.append(
            f"missing localization runtime consumer: "
            f"{localization['runtime_consumer']}")
    else:
        runtime_consumer = runtime_consumer_path.read_text(encoding="utf-8")
        for required_symbol in [
                "ApplyLocalizationResources",
                "CultureInfo.CurrentUICulture",
                "DefaultThreadCurrentUICulture"]:
            if required_symbol not in runtime_consumer:
                errors.append(
                    f"localization runtime consumer missing {required_symbol}")

    if errors:
        fail(errors)

    print(
        "frontend-quality-validation: PASS "
        f"(viewmodels={len(policy['view_models'])}; "
        f"navigation_tests={len(navigation['required_tests'])}; "
        f"cultures={len(catalogs)}; resource_keys={len(required)}; "
        "runtime_switch=enabled)"
    )


if __name__ == "__main__":
    main()
