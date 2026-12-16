# ERP Regulatory and Reporting Authority Registry

## Status

Engineering authority verification performed: **2026-12-08**.

This registry is an engineering control, not a legal/tax/accounting opinion. Every regulated feature must refresh its current official authority before production activation and before any specific compliance claim. Historical or secondary material never outranks a current official source.

## Review policy

- refresh before any release that activates tax, e-invoicing, payroll/statutory, privacy or IFRS-sensitive behavior;
- refresh when an official change notice/technical guide is detected;
- otherwise refresh no later than the listed next-review date;
- record source/version/effective date, detected delta, affected requirements/tests and professional-review disposition;
- a stale/unavailable mandatory authority blocks production activation of the affected regulated behavior.

## Current registry

| ID | Domain | Primary authority | Current official surface | Verified | Next review no later than | Current engineering observation |
|---|---|---|---|---|---|---|
| JO-ISTD-EINV | Jordan National E-Invoicing | Income and Sales Tax Department | https://www.istd.gov.jo/AR/Pages/%D9%86%D8%B8%D8%A7%D9%85_%D8%A7%D9%84%D9%81%D9%88%D8%AA%D8%B1%D8%A9_%D8%A7%D9%84%D9%88%D8%B7%D9%86%D9%8A | 2026-12-08 | 2027-03-08 or before activation | Official portal exposes registration/linking, the 2023 invoicing regulation, guidance, announcements and instructions; page reports update 2026-08-06. |
| JO-ISTD-EINV-GUIDES | E-Invoicing technical/onboarding guidance | Income and Sales Tax Department | https://www.istd.gov.jo/AR/List/%D8%A7%D9%84%D8%A7%D8%AF%D9%84%D8%A9_%D8%A7%D9%84%D8%A7%D8%B1%D8%B4%D8%A7%D8%AF%D9%8A%D8%A9_%D9%84%D9%86%D8%B8%D8%A7%D9%85_%D8%A7%D9%84%D9%81%D9%88%D8%AA%D8%B1%D8%A9_%D8%A7%D9%84%D9%88%D8%B7%D9%86%D9%8A | 2026-12-08 | 2027-03-08 or before adapter contract freeze | Official guide index currently lists FAQ, joining procedures, invoice-organization procedures and the technical integration guide. |
| JO-ISTD-TAX-LAWS | Income/general sales tax | Income and Sales Tax Department | https://istd.gov.jo/EN/List/Laws | 2026-12-08 | 2027-03-08 or before tax-rule activation | Official law index remains the source route for tax law text; rates/treatments are not frozen into this governance stage. |
| JO-PDPL-LAW | Personal Data Protection Law No. 24 of 2023 | Ministry of Digital Economy and Entrepreneurship / Personal Data Protection Council & Unit | https://www.modee.gov.jo/ebv4.0/root_storage/en/eb_list_page/official_translation_of_the_personal_data_protection_law_no.24_of_2023_-_stamped-2.pdf | 2026-12-08 | 2027-03-08 or before privacy feature activation | Official law identifies the Ministry, Council and regulatory Unit; production interpretation remains professional/legal-review sensitive. |
| JO-PDPL-RULES | PDPL regulations/instructions/guides | Ministry of Digital Economy and Entrepreneurship | https://modee.gov.jo/AR/List/%D8%A7%D9%84%D9%82%D9%88%D8%A7%D9%86%D9%8A%D9%86_%D9%88%D8%A7%D9%84%D8%A3%D9%86%D8%B8%D9%85%D8%A9_%D9%88_%D8%A7%D9%84%D8%AA%D8%B9%D9%84%D9%8A%D9%85%D8%A7%D8%AA_%D8%A7%D9%84%D8%B5%D8%A7%D8%AF%D8%B1%D8%A9_%D8%A8%D9%85%D9%82%D8%AA%D8%B6%D8%A7%D9%87 | 2026-12-08 | 2027-03-08 or before privacy release | Current official list includes 2025 disclosure rules, DPO accreditation criteria, Council instructions, controller/processor/DPO register instructions, technical/organizational security instructions, privacy-policy guidance and DPIA guidance/forms. |
| JO-PDPL-FAQ | PDPL operational interpretation surface | Ministry of Digital Economy and Entrepreneurship | https://modee.gov.jo/EN/Pages/FAQs | 2026-12-08 | 2027-03-08 | Official FAQ states the law took effect 2024-03-17 and identifies financial information as sensitive personal data. |
| IFRS-2026 | IFRS Accounting Standards required at 1 January 2026 | IFRS Foundation / IASB | https://www.ifrs.org/news-and-events/news/2026/01/now-available-ifrs-accounting-standards-required-2026-two-editions/ | 2026-12-08 | 2026-12-31 | IFRS Foundation states the Required 2026 edition contains authoritative pronouncements required at 2026-01-01. |
| IFRS-JORDAN | Jordan IFRS jurisdiction profile | IFRS Foundation | https://www.ifrs.org/use-around-the-world/use-of-ifrs-standards-by-jurisdiction/view-jurisdiction/jordan/ | 2026-12-08 | before any jurisdiction-specific claim | Useful jurisdiction baseline but profile says last updated 2016; cannot alone establish current Jordan regulatory obligations. |
| JO-JSC-IFRS18 | IFRS 18 readiness for JSC-supervised companies | Jordan Securities Commission | https://www.jsc.gov.jo/News/en/12695 | 2026-12-08 | 2026-12-31 | JSC reported a readiness-plan requirement for supervised companies and notes IFRS 18 is mandatory for annual periods beginning on/after 2027-01-01. |

## Authority strength and conflicts

Official issuer/government/regulator surfaces establish current-state authority for their scope. Professional interpretation is still required where applicability depends on legal form, sector, tax registration, reporting framework or contractual claim.

If sources conflict:

1. stop activation of affected regulated behavior;
2. preserve both source records and dates;
3. classify the conflict as configuration, contract, accounting or legal-review change;
4. obtain the appropriate professional interpretation;
5. update requirements, tests and effective-dated configuration only after resolution.

## Non-claim boundary

This registry proves that current official sources were located and reviewed on the stated date. It does not prove that unimplemented ERP modules comply with them, nor does it authorize “fully Jordan-compliant”, “IFRS certified” or equivalent blanket claims.
