from __future__ import annotations

import re
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]

required_paths = [
    ".gitignore", ".gitattributes", ".editorconfig", "global.json",
    "Directory.Build.props", "NuGet.config", "SECURITY.md", "CONTRIBUTING.md",
    ".github/CODEOWNERS", ".github/workflows/governance.yml",
    ".config/dotnet-tools.json",
    "docs/governance/repository-policy.md", "docs/governance/change-control.md",
    "docs/governance/naming-policy.md", "docs/governance/source-authority.md",
    "docs/governance/erp-expansion-governance-closure.md",
    "docs/requirements/requirements-registry.md",
    "docs/requirements/erp-expansion-requirements.md",
    "docs/architecture/decisions/README.md",
    "docs/compliance/authority-registry.md",
    "docs/compliance/jordan-tax-einvoicing-baseline.md",
    "docs/architecture/ifrs-reporting-close-blueprint.md",
    "docs/compliance/privacy-data-governance-baseline.md",
    "docs/testing/erp-test-acceptance-master-plan.md",
    "docs/testing/coverage-policy.json",
    "docs/testing/quality-engineering-gates.md",
    "docs/testing/advanced-risk-test-policy.json",
    "docs/testing/mutation-testing-policy.json",
    "docs/testing/performance-regression-policy.json",
    "docs/testing/frontend-quality-policy.json",
    "docs/testing/github-action-runtime-policy.json",
    "docs/compliance/erp-professional-review-checkpoints.md",
    "docs/architecture/erp-accounting-domain-blueprint.md",
    "docs/database/erp-data-model-migration-strategy.md",
    "docs/api/erp-api-integration-contracts.md",
    "docs/architecture/decisions/erp-module-boundaries.md",
    "docs/architecture/decisions/cross-module-financial-posting.md",
    "docs/architecture/decisions/effective-dated-regulatory-rules.md",
    "docs/architecture/decisions/external-integration-boundary.md",
    "docs/architecture/decisions/document-storage-and-evidence-integrity.md",
    "docs/architecture/decisions/bilingual-localization-boundary.md",
    "docs/architecture/decisions/currency-precision-and-rate-convention.md",
    "docs/architecture/decisions/tax-calculation-and-rate-resolution.md",
    "docs/architecture/decisions/sales-source-lifecycle-and-receivables.md",
    "docs/architecture/sales-and-receivables.md",
    "docs/testing/environment-validation.md",
    "docs/operations/deployment-assurance.md",
    "docs/api/application-releases.md",
    "docs/operations/deployment-rehearsal.md",
    "docs/release/deployment-control.json",
    "docs/release/deployment-closure.md",
    "tools/hash_release_artifacts.py",
    "tools/capture_deployment_rehearsal.py",
    "tools/validate_deployment_rehearsal.py",
    "tools/validate_deployment_control.py",
    "tools/validate_coverage.py",
    "tools/validate_advanced_risk_tests.py",
    "tools/run_targeted_mutation_tests.py",
    "tools/validate_performance_regression.py",
    "tools/generate_sbom.py",
    "tools/validate_sbom.py",
    "tools/validate_frontend_quality.py",
    "tools/validate_action_runtime_policy.py",
    "tools/validate_release_gate_topology.py",
    "tools/validate_action_pins.py",
    "planning/source-manifest.md",
    "planning/erp-expansion-governance.md",
    "planning/archive/initial-v1-delivery/bootstrap-exception.md",
    "planning/environment-limitations.md",
]

required_directories = [
    "docs/governance", "docs/requirements", "docs/architecture", "docs/database",
    "docs/api", "docs/security", "docs/testing", "docs/operations",
    "docs/compliance", "docs/release",
]

required_requirement_ids = [
    *(f"ACC-{i:03d}" for i in range(1, 11)),
    *(f"REL-{i:03d}" for i in range(1, 4)),
    "SEC-001", "SEC-002", "AUD-001", "API-001", "API-002", "DOC-001",
    *(f"ERP-{i:03d}" for i in range(1, 24)),
]
required_adr_ids = [f"ADR-{i:03d}" for i in range(1, 49)]
errors = []

for rel in required_paths:
    if not (ROOT / rel).is_file():
        errors.append(f"Missing required file: {rel}")

for rel in required_directories:
    p = ROOT / rel
    if not p.is_dir() or not any(p.iterdir()):
        errors.append(f"Missing or empty documentation directory: {rel}")

manifest = (ROOT / "planning/source-manifest.md").read_text(encoding="utf-8")
manifest_rows = re.findall(r"^\|\s*(\d{2})\s*\|", manifest, flags=re.MULTILINE)
if manifest_rows != [f"{i:02d}" for i in range(1, 19)]:
    errors.append("Source manifest must contain exactly documents 01 through 18.")

registry = (ROOT / "docs/requirements/requirements-registry.md").read_text(encoding="utf-8")
for item in required_requirement_ids:
    if item not in registry:
        errors.append(f"Missing requirement ID: {item}")


expansion_requirements = (ROOT / "docs/requirements/erp-expansion-requirements.md").read_text(encoding="utf-8")
expansion_ids = re.findall(r"^\|\s*(ERP-\d{3})\s*\|", expansion_requirements, flags=re.MULTILINE)
expected_expansion_ids = [f"ERP-{i:03d}" for i in range(1, 24)]
if expansion_ids != expected_expansion_ids:
    errors.append("ERP expansion traceability must contain exactly ERP-001 through ERP-023 in order.")

for item in expected_expansion_ids:
    registry_rows = len(re.findall(rf"^\|\s*{re.escape(item)}\s*\|", registry, flags=re.MULTILINE))
    if registry_rows != 1:
        errors.append(f"Requirement registry must contain exactly one row for {item}; found {registry_rows}.")

def requirement_status_rows(text: str) -> dict[str, str]:
    rows: dict[str, str] = {}
    for line in text.splitlines():
        match = re.match(r"^\|\s*(ERP-\d{3})\s*\|", line)
        if match:
            cells = [cell.strip() for cell in line.strip().strip("|").split("|")]
            rows[match.group(1)] = cells[-1]
    return rows


registry_status = requirement_status_rows(registry)
traceability_status = requirement_status_rows(expansion_requirements)
for item in expected_expansion_ids:
    registry_state = registry_status.get(item, "")
    traceability_state = traceability_status.get(item, "")
    registry_implemented = registry_state.startswith("IMPLEMENTED")
    traceability_implemented = traceability_state.startswith("IMPLEMENTED")
    if registry_implemented != traceability_implemented:
        errors.append(
            f"{item} implementation status differs between the requirement registry "
            f"({registry_state or 'missing'}) and ERP traceability ({traceability_state or 'missing'})."
        )
    if not (registry_implemented or registry_state.startswith("REGISTERED")):
        errors.append(f"{item} registry status must be REGISTERED or IMPLEMENTED; found {registry_state or 'missing'}.")


adr_text = "\n".join(
    p.read_text(encoding="utf-8")
    for p in (ROOT / "docs/architecture/decisions").glob("*.md")
    if p.name != "README.md"
)
for item in required_adr_ids:
    if item not in adr_text:
        errors.append(f"Missing architecture decision: {item}")


expansion_adr_files = {
    "ADR-019": "docs/architecture/decisions/erp-module-boundaries.md",
    "ADR-020": "docs/architecture/decisions/cross-module-financial-posting.md",
    "ADR-021": "docs/architecture/decisions/effective-dated-regulatory-rules.md",
    "ADR-022": "docs/architecture/decisions/external-integration-boundary.md",
    "ADR-023": "docs/architecture/decisions/document-storage-and-evidence-integrity.md",
    "ADR-024": "docs/architecture/decisions/bilingual-localization-boundary.md",
    "ADR-025": "docs/architecture/decisions/currency-precision-and-rate-convention.md",
    "ADR-026": "docs/architecture/decisions/tax-calculation-and-rate-resolution.md",
    "ADR-027": "docs/architecture/decisions/purchasing-source-lifecycle-and-matching.md",
    "ADR-028": "docs/architecture/decisions/pdf-export-renderer.md",
    "ADR-029": "docs/architecture/decisions/organizational-dimensions-model.md",
    "ADR-030": "docs/architecture/decisions/approval-workflow-engine-decision.md",
    "ADR-031": "docs/architecture/decisions/privacy-data-governance-controls.md",
    "ADR-032": "docs/architecture/decisions/database-financial-immutability-guards.md",
    "ADR-033": "docs/architecture/decisions/transport-security-sessions-and-maintenance-mode.md",
    "ADR-034": "docs/architecture/decisions/sales-source-lifecycle-and-receivables.md",
    "ADR-035": "docs/architecture/decisions/jordan-national-einvoicing-jofotara.md",
    "ADR-036": "docs/architecture/decisions/cash-banking-and-treasury.md",
    "ADR-037": "docs/architecture/decisions/inventory-valuation-and-warehousing.md",
    "ADR-038": "docs/architecture/decisions/fixed-assets-cost-model-and-lifecycle.md",
    "ADR-039": "docs/architecture/decisions/period-and-year-end-closing-and-opening-balance-rollover.md",
    "ADR-040": "docs/architecture/decisions/ifrs-accounting-readiness-and-report-mapping-governance.md",
    "ADR-041": "docs/architecture/decisions/financial-statements-derivation-and-output-lineage.md",
    "ADR-042": "docs/architecture/decisions/budgeting-and-forecasting-governance.md",
    "ADR-043": "docs/architecture/decisions/payroll-and-employee-accounting.md",
    "ADR-044": "docs/architecture/decisions/advanced-audit-and-compliance.md",
    "ADR-045": "docs/architecture/decisions/reporting-and-business-intelligence.md",
    "ADR-046": "docs/architecture/decisions/enterprise-operations.md",
    "ADR-047": "docs/architecture/decisions/advanced-ifrs-accounting-extensions.md",
    "ADR-048": "docs/architecture/decisions/jordan-withholding-and-corporate-income-tax.md",
}
adr_index = (ROOT / "docs/architecture/decisions/README.md").read_text(encoding="utf-8")
for adr_id, rel_path in expansion_adr_files.items():
    decision_text = (ROOT / rel_path).read_text(encoding="utf-8")
    if f"**ID:** {adr_id}" not in decision_text:
        errors.append(f"{rel_path} must declare {adr_id}.")
    if "**Status:** Accepted" not in decision_text:
        errors.append(f"{rel_path} must remain Accepted unless changed through governed ADR review.")
    if adr_index.count(f"| {adr_id} |") != 1:
        errors.append(f"Architecture decision index must contain exactly one row for {adr_id}.")

for p in ROOT.rglob("*"):
    if not p.is_file():
        continue
    rel = p.relative_to(ROOT).as_posix()
    if rel.startswith(".git/") or rel.startswith("planning/"):
        continue
    if re.search(r"(^|/)(P\d{2}([_-]W\d{2})?|Phase\d+|Step\d+)([_./-]|$)", rel, re.I):
        errors.append(f"Planning identifier leaked into permanent artifact path: {rel}")

blocked = {".bak", ".mdf", ".ldf", ".ndf", ".trn", ".pfx", ".p12", ".key"}
for p in ROOT.rglob("*"):
    if p.is_file() and p.suffix.lower() in blocked:
        errors.append(f"Sensitive/generated file type committed: {p.relative_to(ROOT)}")

patterns = [
    re.compile(r"ghp_[A-Za-z0-9]{20,}"),
    re.compile(r"github_pat_[A-Za-z0-9_]{20,}"),
    re.compile(r"-----BEGIN (?:RSA |EC |OPENSSH )?PRIVATE KEY-----"),
    re.compile(r"(?i)(?:password|pwd)\s*=\s*[^;\s$<{][^;\r\n]{5,}"),
]
for p in ROOT.rglob("*"):
    if not p.is_file() or ".git" in p.parts:
        continue
    try:
        content = p.read_text(encoding="utf-8")
    except UnicodeDecodeError:
        continue
    if any(pattern.search(content) for pattern in patterns):
        errors.append(f"Potential secret pattern detected in {p.relative_to(ROOT)}")


authority_registry = (ROOT / "docs/compliance/authority-registry.md").read_text(encoding="utf-8")
for authority_id in ["JO-ISTD-EINV", "JO-ISTD-TAX-LAWS", "JO-PDPL-LAW", "JO-PDPL-RULES", "IFRS-2026", "JO-JSC-IFRS18"]:
    if authority_id not in authority_registry:
        errors.append(f"Missing ERP authority registry entry: {authority_id}")
if "2026-12-08" not in authority_registry:
    errors.append("ERP authority registry must record its current verification date.")

erp_review = (ROOT / "docs/compliance/erp-professional-review-checkpoints.md").read_text(encoding="utf-8")
for checkpoint in ["PR-TAX", "PR-EINV", "PR-IFRS", "PR-PAYROLL", "PR-PRIVACY", "PR-MARKET"]:
    if checkpoint not in erp_review:
        errors.append(f"Missing ERP professional review checkpoint: {checkpoint}")


erp_closure = (ROOT / "docs/governance/erp-expansion-governance-closure.md").read_text(encoding="utf-8")
for closure_key in [
    "ERP-001", "ERP-023", "ADR-019", "ADR-024",
    "BC-A Additive", "BC-C Breaking", "API-A Additive", "API-C Breaking",
    "Feature-flag policy", "2026-12-08", "2027-03-08", "2026-12-31",
    "PR-TAX", "PR-EINV", "PR-IFRS", "PR-PAYROLL", "PR-PRIVACY", "PR-MARKET",
]:
    if closure_key not in erp_closure:
        errors.append(f"ERP expansion closure is missing reconciliation key: {closure_key}")

if errors:
    print("Governance validation FAILED:")
    for error in errors:
        print(f" - {error}")
    sys.exit(1)

print("Governance validation PASSED")
print(f"Controlled source documents: {len(manifest_rows)}")
print(f"Required requirements: {len(required_requirement_ids)}")
print(f"Required architecture decisions: {len(required_adr_ids)}")
