from __future__ import annotations

import json
import re
import sys
from pathlib import Path
from urllib.parse import urlparse

ROOT = Path(__file__).resolve().parents[1]
GATE = ROOT / "docs" / "compliance" / "professional-review-gate.json"
README = ROOT / "docs" / "compliance" / "README.md"

EXPECTED_AREAS = [
    "target_entity_legal_form_and_sector",
    "income_tax_books_records_and_retention",
    "general_sales_tax_books_records_and_retention",
    "computerized_records_integrity_and_draft_lifecycle",
    "supporting_document_and_source_document_practice",
    "financial_statement_reporting_and_audit_expectations",
    "national_e_invoicing_scope_and_integration_boundary",
    "access_audit_and_user_attribution_controls",
    "backup_restore_retention_and_evidentiary_requirements",
    "deferred_maker_checker_and_binary_attachments",
]
ALLOWED_HOSTS = {"istd.gov.jo", "www.istd.gov.jo", "ccd.gov.jo", "www.ccd.gov.jo"}

def fail(message: str) -> None:
    print(f"professional-review: {message}", file=sys.stderr)
    raise SystemExit(1)

def main() -> None:
    try:
        data = json.loads(GATE.read_text(encoding="utf-8"))
    except (FileNotFoundError, json.JSONDecodeError) as exc:
        fail(str(exc))

    if data.get("schema_version") != 1:
        fail("schema_version must be 1")
    if data.get("review_status") != "pending_external_professional_review":
        fail("review_status must remain pending until a documented external professional sign-off exists")
    if data.get("statutory_claim_allowed") is not False:
        fail("statutory_claim_allowed must remain false until professional sign-off")
    if data.get("required_review_areas") != EXPECTED_AREAS:
        fail("required review areas changed or are incomplete")

    sources = data.get("official_sources")
    if not isinstance(sources, list) or len(sources) < 7:
        fail("official source baseline is incomplete")
    ids = {source.get("id") for source in sources if isinstance(source, dict)}
    for required in {"JO-ISTD-INCOME-23-24", "JO-ISTD-GST-38-39", "JO-ISTD-EINV-2026", "JO-CCD-COMPANIES-LAW"}:
        if required not in ids:
            fail(f"missing required official source {required}")

    for source in sources:
        url = source.get("url")
        if not isinstance(url, str) or not url.startswith("https://"):
            fail(f"invalid official source URL for {source.get('id')}")
        host = urlparse(url).hostname
        if host not in ALLOWED_HOSTS:
            fail(f"unapproved authority host {host!r} for {source.get('id')}")
        if not source.get("reviewer_focus"):
            fail(f"reviewer_focus is required for {source.get('id')}")

    signoff = data.get("signoff_record")
    if not isinstance(signoff, dict):
        fail("signoff_record is required")
    if any(value is not None for value in signoff.values()):
        fail("signoff_record must remain empty until real external review evidence exists")

    compliance_text = README.read_text(encoding="utf-8").lower()
    if "qualified professional review" not in compliance_text:
        fail("compliance README lost the qualified-professional-review boundary")

    guard = data.get("release_claim_guard", {})
    public_surfaces = guard.get("public_surfaces", [])
    blocked = guard.get("prohibited_positive_claims", [])
    if not public_surfaces or not blocked:
        fail("release claim guard is incomplete")

    for rel in public_surfaces:
        path = ROOT / rel
        if not path.is_file():
            fail(f"missing public release surface {rel}")
        text = path.read_text(encoding="utf-8")
        for phrase in blocked:
            if re.search(re.escape(phrase), text, flags=re.IGNORECASE):
                fail(f"prohibited positive compliance claim {phrase!r} found in {rel}")

    print(f"professional-review: PASS ({len(EXPECTED_AREAS)} review areas; {len(sources)} official sources; external sign-off pending)")

if __name__ == "__main__":
    main()
