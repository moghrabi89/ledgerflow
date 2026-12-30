from __future__ import annotations

import json
import re
import xml.etree.ElementTree as ET
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
POLICY = ROOT / "docs" / "testing" / "frontend-quality-policy.json"
XAML_KEY = "{http://schemas.microsoft.com/winfx/2006/xaml}Key"
ARABIC = re.compile(r"[\u0600-\u06ff]")
DYNAMIC_RESOURCE = re.compile(r"DynamicResource\s+([A-Za-z0-9_]+)")
VISIBLE_XAML_ATTRIBUTE = re.compile(
    r'\b(?:Title|Text|Content|Header|AutomationProperties\.Name)="([^"]*)"'
)
QUOTED_STRING_FORMAT = re.compile(r"StringFormat='([^']+)'")
FORMAT_PLACEHOLDER = re.compile(r"\{(\d+)(?:[^}]*)\}")
HARDCODED_HEX_COLOR = re.compile(r"#[0-9A-Fa-f]{6,8}\b")


def validate_theme_discipline(errors: list[str]) -> int:
    desktop_root = ROOT / "src" / "LedgerFlow.Desktop"
    theme_path = desktop_root / "Resources" / "Themes" / "Theme.xaml"
    app_xaml = desktop_root / "App.xaml"

    if not theme_path.is_file():
        errors.append("missing centralized desktop theme dictionary: Resources/Themes/Theme.xaml")
    if app_xaml.is_file():
        app_text = app_xaml.read_text(encoding="utf-8")
        if "/Resources/Themes/Theme.xaml" not in app_text:
            errors.append("App.xaml must merge /Resources/Themes/Theme.xaml")

    checked_files: list[Path] = []
    main_window = desktop_root / "MainWindow.xaml"
    if main_window.is_file():
        checked_files.append(main_window)
    views_dir = desktop_root / "Views"
    if views_dir.is_dir():
        checked_files.extend(sorted(views_dir.glob("*.xaml")))

    for path in checked_files:
        text = path.read_text(encoding="utf-8")
        hex_matches = sorted(set(HARDCODED_HEX_COLOR.findall(text)))
        if hex_matches:
            errors.append(
                f"hard-coded hex color(s) in {path.relative_to(ROOT)} "
                f"(use Theme* brushes from Resources/Themes/Tokens.xaml): "
                + ", ".join(hex_matches)
            )

        if path.parent == views_dir:
            root = ET.parse(path).getroot()
            for element in root.iter():
                tag = element.tag.split("}")[-1]
                if tag != "Button":
                    continue
                if "Width" in element.attrib and "GhostIconButtonStyle" not in element.attrib.get("Style", ""):
                    errors.append(
                        f"fixed Button Width={element.attrib['Width']!r} in "
                        f"{path.relative_to(ROOT)} (use MinWidth and Padding instead)"
                    )

    return len(checked_files)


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


def contains_user_text(value: str) -> bool:
    return bool(re.search(r"[A-Za-z\u0600-\u06ff]{2,}", value))


def validate_feature_localization(
    localization: dict[str, object],
    catalogs: dict[str, dict[str, str]],
    errors: list[str],
) -> tuple[int, int]:
    feature = localization["feature_localization"]
    views_root = ROOT / feature["views_root"]
    view_models_root = ROOT / feature["view_models_root"]
    reference_keys = set(catalogs.get(localization["default_culture"], {}))

    xaml_files = sorted(views_root.glob("*.xaml"))
    dynamic_keys: set[str] = set()
    for path in xaml_files:
        text = path.read_text(encoding="utf-8")
        dynamic_keys.update(DYNAMIC_RESOURCE.findall(text))

        for value in VISIBLE_XAML_ATTRIBUTE.findall(text):
            if value.startswith("{") or not contains_user_text(value):
                continue
            errors.append(
                f"hard-coded user-visible XAML text in "
                f"{path.relative_to(ROOT)}: {value!r}"
            )

        for value in QUOTED_STRING_FORMAT.findall(text):
            if contains_user_text(value):
                errors.append(
                    f"localized label embedded in XAML StringFormat in "
                    f"{path.relative_to(ROOT)}: {value!r}"
                )

    missing_dynamic = sorted(
        key for key in (dynamic_keys - reference_keys)
        if not key.startswith("Theme")
    )
    if missing_dynamic:
        errors.append(
            "DynamicResource keys missing from localization catalogs: "
            + ", ".join(missing_dynamic)
        )

    forbidden_patterns = {
        "direct StatusMessage assignment": re.compile(r"\bStatusMessage\s*="),
        "legacy status backing field": re.compile(r"\b_statusMessage\b"),
        "hard-coded validation issue": re.compile(r'issues\.Add\(\s*\$?"'),
    }
    base_path = (ROOT / feature["localized_view_model_base"]).resolve()
    for path in sorted(view_models_root.glob("*.cs")):
        if path.resolve() == base_path:
            continue
        text = path.read_text(encoding="utf-8")
        for label, pattern in forbidden_patterns.items():
            if pattern.search(text):
                errors.append(
                    f"{label} in localized ViewModel: {path.relative_to(ROOT)}"
                )

    for path in sorted(views_root.glob("*.xaml.cs")):
        text = path.read_text(encoding="utf-8")
        for match in re.finditer(r"MessageBox\.Show\((.*?)\);", text, re.DOTALL):
            block = re.sub(
                r'(?:GetString|Format)\("[A-Za-z0-9_]+"',
                "(localized",
                match.group(1),
            )
            for literal in re.findall(r'"([^"]*)"', block):
                if contains_user_text(literal):
                    errors.append(
                        f"hard-coded MessageBox text in "
                        f"{path.relative_to(ROOT)}: {literal!r}"
                    )
        for pattern_name, pattern in [
            ("window/dialog title", re.compile(r'\bTitle\s*=\s*\$?"([^"]+)')),
            ("file-dialog filter", re.compile(r'\bFilter\s*=\s*\$?"([^"]+)')),
            ("dialog invocation", re.compile(r'\bEvidenceOpenDialog\(\s*"([^"]+)')),
        ]:
            for match in pattern.finditer(text):
                if contains_user_text(match.group(1)):
                    errors.append(
                        f"hard-coded {pattern_name} in "
                        f"{path.relative_to(ROOT)}: {match.group(1)!r}"
                    )

    for relative in feature["canonical_option_consumers"]:
        path = ROOT / relative
        text = path.read_text(encoding="utf-8")
        if 'DisplayMemberPath="DisplayName"' not in text:
            errors.append(f"localized option display path missing: {relative}")
        if 'SelectedValuePath="Value"' not in text:
            errors.append(f"canonical option value path missing: {relative}")

    for relative in feature["canonical_option_sources"]:
        path = ROOT / relative
        text = path.read_text(encoding="utf-8")
        if "LocalizedOption" not in text:
            errors.append(f"localized canonical options missing: {relative}")
        if "SelectedValuePath = nameof(LocalizedOption.Value)" not in text:
            errors.append(f"canonical SelectedValuePath missing: {relative}")

    return len(xaml_files), len(dynamic_keys)


RUN_TEXT_BINDING = re.compile(r"<Run\b[^>]*?\bText\s*=\s*\"\{Binding(?P<body>[^}]*)\}\"", re.DOTALL)
EXPLICIT_DISPLAY_MODE = re.compile(r"\bMode\s*=\s*(OneWay|OneTime)\b")


def validate_display_only_run_bindings(errors: list[str]) -> int:
    """Run.Text binds TwoWay by default; a display Run must declare a one-way mode."""
    checked = 0
    for path in sorted((ROOT / "src" / "LedgerFlow.Desktop").rglob("*.xaml")):
        text = path.read_text(encoding="utf-8")
        for match in RUN_TEXT_BINDING.finditer(text):
            checked += 1
            if not EXPLICIT_DISPLAY_MODE.search(match.group("body")):
                line = text.count("\n", 0, match.start()) + 1
                errors.append(
                    f"{path.relative_to(ROOT).as_posix()}:{line} Run.Text binding must declare "
                    "Mode=OneWay or Mode=OneTime because Run.Text binds TwoWay by default"
                )
    return checked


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
        test_class_name = entry.get("test_class", f"{class_name}Tests")
        if not re.search(rf"\bclass\s+{re.escape(class_name)}\b", source_text):
            errors.append(f"{class_name} source declaration not found")
        if not re.search(rf"\bclass\s+{re.escape(test_class_name)}\b", test_text):
            errors.append(f"{class_name} test class not found in {entry['test']}")
        if "[Fact]" not in test_text and "[Theory]" not in test_text:
            errors.append(f"{class_name} has no executable Fact/Theory")

    navigation = policy["navigation"]
    nav_source = ROOT / navigation["source"]
    if not nav_source.is_file():
        errors.append(f"missing navigation source: {navigation['source']}")
    nav_test = (ROOT / navigation["test"]).read_text(encoding="utf-8")
    for test_name in navigation["required_tests"]:
        if not re.search(rf"\b{re.escape(test_name)}\s*\(", nav_test):
            errors.append(
                f"required navigation failure/behavior test missing: {test_name}"
            )

    localization = policy["localization"]
    catalogs: dict[str, dict[str, str]] = {}
    for culture, relative in localization["catalogs"].items():
        path = ROOT / relative
        if not path.is_file():
            errors.append(
                f"missing localization catalog for {culture}: {relative}"
            )
            continue
        try:
            catalogs[culture] = resource_catalog(path)
        except (ET.ParseError, ValueError) as exception:
            errors.append(f"invalid localization catalog {culture}: {exception}")

    supported = localization["supported_cultures"]
    if set(supported) != set(localization["catalogs"]):
        errors.append(
            "supported localization cultures must exactly match catalog cultures"
        )

    default_culture = localization["default_culture"]
    if default_culture not in supported:
        errors.append("default localization culture is not supported")

    required = set(localization["required_keys"])
    invariant_arabic = set(localization["arabic_invariant_keys"])
    if catalogs:
        reference = catalogs.get(default_culture, next(iter(catalogs.values())))
        reference_keys = set(reference)
        for culture, values in catalogs.items():
            keys = set(values)
            missing = sorted(required - keys)
            parity = sorted(reference_keys ^ keys)
            blanks = sorted(key for key, value in values.items() if not value.strip())
            if missing:
                errors.append(
                    f"{culture} missing required keys: {', '.join(missing)}"
                )
            if parity:
                errors.append(
                    f"{culture} resource-key parity mismatch: {', '.join(parity)}"
                )
            if blanks:
                errors.append(
                    f"{culture} blank resource values: {', '.join(blanks)}"
                )

        arabic = catalogs.get("ar-JO", {})
        missing_arabic = sorted(
            key
            for key, value in arabic.items()
            if key not in invariant_arabic and not ARABIC.search(value)
        )
        if missing_arabic:
            errors.append(
                "ar-JO resources without Arabic text: "
                + ", ".join(missing_arabic)
            )

        if "en-US" in catalogs and "ar-JO" in catalogs:
            for key, english_value in catalogs["en-US"].items():
                english_placeholders = set(FORMAT_PLACEHOLDER.findall(english_value))
                arabic_placeholders = set(
                    FORMAT_PLACEHOLDER.findall(catalogs["ar-JO"][key])
                )
                if english_placeholders != arabic_placeholders:
                    errors.append(
                        f"format-placeholder mismatch for {key}: "
                        f"en={sorted(english_placeholders)} "
                        f"ar={sorted(arabic_placeholders)}"
                    )

    consumer_path = ROOT / localization["consumer"]
    consumer = consumer_path.read_text(encoding="utf-8")
    for key in required:
        if f"DynamicResource {key}" not in consumer:
            errors.append(
                f"shell resource is not consumed by MainWindow: {key}"
            )

    if 'FlowDirection="{Binding LayoutDirection}"' not in consumer:
        errors.append(
            "MainWindow must bind FlowDirection to the shared localization state"
        )
    if 'Command="{Binding SetCultureCommand}"' not in consumer:
        errors.append(
            "MainWindow must expose the shared runtime culture switch command"
        )

    locale_presentation = localization["locale_presentation"]
    if locale_presentation["shell_language_binding"] not in consumer:
        errors.append(
            "MainWindow must inherit WPF Language from the shared localization state"
        )

    runtime_service_path = ROOT / localization["runtime_service"]
    runtime_test_path = ROOT / localization["runtime_service_test"]
    runtime_consumer_path = ROOT / localization["runtime_consumer"]

    if not runtime_service_path.is_file():
        errors.append(
            f"missing localization runtime service: "
            f"{localization['runtime_service']}"
        )
    else:
        runtime_service = runtime_service_path.read_text(encoding="utf-8")
        for culture in supported:
            if culture not in runtime_service:
                errors.append(
                    f"runtime localization service does not declare {culture}"
                )
        for required_symbol in [
            "CultureChanged",
            "GetResourceDictionaryPath",
            "GetFlowDirection",
            "GetString",
            "Format",
            "FormatNumber",
            "TryParseNumber",
            "FormatDate",
            "TryParseDate",
        ]:
            if required_symbol not in runtime_service:
                errors.append(
                    f"runtime localization service missing {required_symbol}"
                )

    if not runtime_test_path.is_file():
        errors.append(
            f"missing localization runtime test: "
            f"{localization['runtime_service_test']}"
        )
    else:
        runtime_test = runtime_test_path.read_text(encoding="utf-8")
        if not re.search(r"\bclass\s+LocalizationServiceTests\b", runtime_test):
            errors.append("LocalizationServiceTests declaration not found")
        if "[Fact]" not in runtime_test:
            errors.append("LocalizationServiceTests has no executable Fact")

    if not runtime_consumer_path.is_file():
        errors.append(
            f"missing localization runtime consumer: "
            f"{localization['runtime_consumer']}"
        )
    else:
        runtime_consumer = runtime_consumer_path.read_text(encoding="utf-8")
        for required_symbol in [
            "ApplyLocalizationResources",
            "CultureInfo.CurrentCulture",
            "CultureInfo.CurrentUICulture",
            "DefaultThreadCurrentCulture",
            "DefaultThreadCurrentUICulture",
        ]:
            if required_symbol not in runtime_consumer:
                errors.append(
                    f"localization runtime consumer missing {required_symbol}"
                )

    for relative in locale_presentation["business_date_views"]:
        path = ROOT / relative
        text = path.read_text(encoding="utf-8")
        if "yyyy-MM-dd" in text:
            errors.append(
                f"invariant business-date presentation remains in {relative}"
            )
        if "StringFormat={}{0:d}" not in text:
            errors.append(
                f"locale-aware short-date presentation missing from {relative}"
            )

    for relative in locale_presentation["financial_views"]:
        text = (ROOT / relative).read_text(encoding="utf-8")
        if "StringFormat=N2" in text:
            errors.append(f"two-decimal financial presentation found in {relative}")
        if "StringFormat=N3" not in text:
            errors.append(f"three-decimal JOD presentation missing from {relative}")

    normalizer_path = ROOT / locale_presentation["search_normalizer"]
    normalizer_test_path = ROOT / locale_presentation["search_normalizer_test"]
    if not normalizer_path.is_file():
        errors.append("Arabic search normalizer source is missing")
    else:
        normalizer_text = normalizer_path.read_text(encoding="utf-8")
        for symbol in [
            "NormalizeOptional",
            "NormalizationForm.FormD",
            "UnicodeCategory.NonSpacingMark",
        ]:
            if symbol not in normalizer_text:
                errors.append(f"Arabic search normalizer missing {symbol}")

    if not normalizer_test_path.is_file():
        errors.append("Arabic search normalizer tests are missing")
    else:
        normalizer_test_text = normalizer_test_path.read_text(encoding="utf-8")
        if "ArabicSearchNormalizerTests" not in normalizer_test_text:
            errors.append("Arabic search normalizer test declaration is missing")

    semantics = (
        ROOT / locale_presentation["database_text_semantics"]
    ).read_text(encoding="utf-8")
    if "SearchTextCollation" not in semantics or "_CI_AI_" not in semantics:
        errors.append("accent-insensitive governed search collation is missing")

    for relative in locale_presentation["search_stores"]:
        text = (ROOT / relative).read_text(encoding="utf-8")
        for symbol in [
            "ArabicSearchNormalizer.NormalizeOptional",
            "ArabicSearchNormalizer.ContainsArabic",
            "DatabaseTextSemantics.SearchTextCollation",
            '.Replace("أ", "ا")',
            '.Replace("ى", "ي")',
        ]:
            if symbol not in text:
                errors.append(f"Arabic search store guard missing {symbol}: {relative}")

    for relative in locale_presentation["application_services"]:
        text = (ROOT / relative).read_text(encoding="utf-8")
        if "ArabicSearchNormalizer.NormalizeOptional(criteria.Search)" not in text:
            errors.append(
                f"application search normalization missing from {relative}"
            )

    keyboard_accessibility = policy["keyboard_accessibility"]
    router_path = ROOT / keyboard_accessibility["router"]
    keyboard_test_path = ROOT / keyboard_accessibility["test"]

    if not router_path.is_file():
        errors.append("accounting keyboard shortcut router is missing")
    else:
        router_text = router_path.read_text(encoding="utf-8")
        for symbol in [
            "Key.N",
            "Key.S",
            "Key.F",
            "Key.P",
            "Key.F5",
            "Key.Escape",
            "AccountingShortcutAction.NewDraft",
            "AccountingShortcutAction.SaveDraft",
            "AccountingShortcutAction.Search",
            "AccountingShortcutAction.PrintPreview",
            "AccountingShortcutAction.Refresh",
            "AccountingShortcutAction.Cancel",
        ]:
            if symbol not in router_text:
                errors.append(f"keyboard shortcut router missing {symbol}")

    if not keyboard_test_path.is_file():
        errors.append("keyboard/accessibility executable tests are missing")
    else:
        keyboard_test = keyboard_test_path.read_text(encoding="utf-8")
        if "KeyboardAccessibilityFoundationTests" not in keyboard_test:
            errors.append("keyboard/accessibility test declaration is missing")
        for symbol in [
            "GovernedAccountingShortcutsResolveDeterministically",
            "NonGovernedKeysRemainAvailableToNativeControlBehavior",
            "HomePersonaIsDerivedFromEffectiveServerPermissions",
        ]:
            if symbol not in keyboard_test:
                errors.append(f"keyboard/accessibility tests missing {symbol}")

    for entry in keyboard_accessibility["critical_views"]:
        xaml_relative = entry["xaml"]
        code_relative = entry["code_behind"]
        xaml_text = (ROOT / xaml_relative).read_text(encoding="utf-8")
        code_text = (ROOT / code_relative).read_text(encoding="utf-8")

        for marker_text in [
            'PreviewKeyDown="',
            'KeyboardNavigation.TabNavigation="Continue"',
            'KeyboardNavigation.DirectionalNavigation="Continue"',
            'x:Name="StatusMessageTextBlock"',
            'Focusable="True"',
            'AutomationProperties.Name="{DynamicResource UiValidationSummary}"',
            'AutomationProperties.LiveSetting="Assertive"',
        ]:
            if marker_text not in xaml_text:
                errors.append(
                    f"critical accessibility marker missing {marker_text}: {xaml_relative}"
                )

        for symbol in [
            "AccountingKeyboardShortcutRouter.Resolve",
            "AccountingShortcutAction.NewDraft",
            "AccountingShortcutAction.SaveDraft",
            "AccountingShortcutAction.Search",
            "AccountingShortcutAction.PrintPreview",
            "AccountingShortcutAction.Refresh",
            "AccountingShortcutAction.Cancel",
            "FocusValidationSummaryIfNeeded",
            "Keyboard.ClearFocus",
        ]:
            if symbol not in code_text:
                errors.append(
                    f"critical keyboard/focus behavior missing {symbol}: {code_relative}"
                )

    role_home = keyboard_accessibility["role_home"]
    resolver_text = (ROOT / role_home["resolver"]).read_text(encoding="utf-8")
    main_view_model_text = (
        ROOT / role_home["main_view_model"]
    ).read_text(encoding="utf-8")
    main_window_text = (ROOT / role_home["main_window"]).read_text(encoding="utf-8")

    for symbol in [
        "PermissionKeys.UsersManage",
        "PermissionKeys.JournalCreate",
        "PermissionKeys.AuditView",
        "HomePersona.Administrator",
        "HomePersona.Accountant",
        "HomePersona.ReviewerAuditor",
        "HomePersona.Support",
    ]:
        if symbol not in resolver_text:
            errors.append(f"role-home resolver missing {symbol}")

    for symbol in [
        "ApplyAuthenticatedUser",
        "HomeRoleName",
        "HomeTitle",
        "HomeDescription",
        "HomeHighlights",
        "AuthenticatedDisplayName",
    ]:
        if symbol not in main_view_model_text:
            errors.append(f"role-home ViewModel missing {symbol}")

    for binding in [
        "{Binding HomeTitle}",
        "{Binding HomeDescription}",
        "{Binding HomeRoleName}",
        "{Binding HomeHighlights}",
        "{Binding AuthenticatedDisplayName}",
    ]:
        if binding not in main_window_text:
            errors.append(f"role-home shell binding missing {binding}")

    for key in role_home["required_resource_keys"]:
        for culture, values in catalogs.items():
            if key not in values:
                errors.append(
                    f"{culture} missing role-home resource key {key}"
                )

    financial_output = policy["financial_output"]
    financial_paths = {
        key: ROOT / financial_output[key]
        for key in [
            "localizer",
            "report_template",
            "document_template",
            "renderer",
            "preview_service",
            "preview_host",
            "company_settings_view",
            "company_settings_service",
            "validation_test",
        ]
    }
    for key, path in financial_paths.items():
        if not path.is_file():
            errors.append(
                f"bilingual financial-output {key} is missing: "
                f"{financial_output[key]}"
            )

    if set(financial_output["supported_cultures"]) != {"en-US", "ar-JO"}:
        errors.append("financial output must be governed for en-US and ar-JO")

    if financial_paths["localizer"].is_file():
        text = financial_paths["localizer"].read_text(encoding="utf-8")
        for symbol in [
            "EnglishCultureName = \"en-US\"",
            "ArabicCultureName = \"ar-JO\"",
            "FlowDirection.RightToLeft",
            "CompanyIdentityLine",
            "د.أ",
        ]:
            if symbol not in text:
                errors.append(
                    f"financial-output localizer missing {symbol}"
                )

    for key in ["report_template", "document_template"]:
        if financial_paths[key].is_file():
            text = financial_paths[key].read_text(encoding="utf-8")
            for symbol in ["FinancialOutputLocalizer.Apply", "cultureName"]:
                if symbol not in text:
                    errors.append(
                        f"{key} is not routed through bilingual output: {symbol}"
                    )

    if financial_paths["renderer"].is_file():
        text = financial_paths["renderer"].read_text(encoding="utf-8")
        for symbol in [
            "ContentFlowDirection",
            "CompanyLogoAssetName",
            "CompanyIdentityLine",
            "\"branding\"",
            "Path.GetFileName",
        ]:
            if symbol not in text:
                errors.append(f"financial renderer missing {symbol}")

    if financial_paths["preview_service"].is_file():
        text = financial_paths["preview_service"].read_text(encoding="utf-8")
        for symbol in [
            "ShowJournalAsync",
            "ShowReceiptAsync",
            "ShowPaymentAsync",
            "GetPrintModelAsync",
            "CurrentCultureName",
        ]:
            if symbol not in text:
                errors.append(f"financial preview service missing {symbol}")

    if financial_paths["preview_host"].is_file():
        text = financial_paths["preview_host"].read_text(encoding="utf-8")
        for symbol in [
            "ApplicationCommands.Print",
            "BlockDirectPrint_CanExecute",
            "args.CanExecute = false",
        ]:
            if symbol not in text:
                errors.append(
                    f"print preview direct-print bypass guard missing {symbol}"
                )

    if financial_paths["company_settings_view"].is_file():
        text = financial_paths["company_settings_view"].read_text(encoding="utf-8")
        for key in [
            "UiTaxRegistrationNo",
            "UiNationalCompanyNo",
            "UiFinancialOutputPresentation",
            "UiReportHeaderEnglish",
            "UiReportHeaderArabic",
            "UiReportLogoAssetName",
        ]:
            if f"DynamicResource {key}" not in text:
                errors.append(
                    f"company presentation setting is not localized: {key}"
                )

    if financial_paths["company_settings_service"].is_file():
        text = financial_paths["company_settings_service"].read_text(encoding="utf-8")
        for symbol in [
            "ReportHeaderEn",
            "ReportHeaderAr",
            "ReportLogoAssetName",
            "IsSafeLogoAssetName",
        ]:
            if symbol not in text:
                errors.append(
                    f"company presentation validation missing {symbol}"
                )

    if financial_paths["validation_test"].is_file():
        text = financial_paths["validation_test"].read_text(encoding="utf-8")
        for symbol in [
            "ArabicTrialBalanceUsesRtlLocalizedLabelsAndAuthoritativeCompanyIdentity",
            "EnglishAndArabicPdfSamplesRenderFromTheExactFixedDocument",
            "LogoRenderingIsRestrictedToTheTrustedBrandingDirectory",
        ]:
            if symbol not in text:
                errors.append(
                    f"bilingual financial-output test missing {symbol}"
                )

    for key in financial_output["required_resource_keys"]:
        for culture, values in catalogs.items():
            if key not in values:
                errors.append(
                    f"{culture} missing financial-output resource key {key}"
                )

    feature_views, dynamic_keys = validate_feature_localization(
        localization,
        catalogs,
        errors,
    )

    run_binding_count = validate_display_only_run_bindings(errors)
    themed_xaml_count = validate_theme_discipline(errors)

    if errors:
        fail(errors)

    print(
        "frontend-quality-validation: PASS "
        f"(viewmodels={len(policy['view_models'])}; "
        f"navigation_tests={len(navigation['required_tests'])}; "
        f"cultures={len(catalogs)}; "
        f"catalog_keys={len(next(iter(catalogs.values()))) if catalogs else 0}; "
        f"feature_views={feature_views}; "
        f"dynamic_resource_keys={dynamic_keys}; "
        "runtime_switch=enabled; feature_localization=guarded; "
        "locale_presentation=guarded; arabic_search=normalized; "
        "keyboard_accessibility=guarded; role_home=permission_persona; "
        "financial_output=bilingual_rtl; "
        f"display_run_bindings={run_binding_count}; "
        f"theme_discipline_views={themed_xaml_count})"
    )


if __name__ == "__main__":
    main()
