# Keyboard, Focus, Accessibility and Role Home Validation

## Purpose

P22 Batch 4 establishes the keyboard-first and accessibility foundation for the critical accounting workspaces and a permission-persona home experience without moving authorization authority into WPF.

## Keyboard standard

The governed shortcut router defines:

- Ctrl+N — New Draft
- Ctrl+S — Save Draft
- Ctrl+F — Search
- Ctrl+P — Print / Preview semantic
- F5 — Refresh
- Esc — cancel the current focus context without mutating accounting data

Journal, Receipt and Payment consume the router. Ctrl+F moves focus to the account lookup search, F5 refreshes the current safe context, and Esc clears focus without triggering an irreversible command. Enter remains unclaimed by the router so native editing behavior cannot accidentally post a financial document.

Ctrl+P is recognized and localized in Batch 4, but actual bilingual financial output execution remains intentionally owned by P22 Batch 5.

## Focus and accessibility

Critical accounting views:

- preserve WPF tab/directional navigation;
- expose named account/party search controls;
- expose a focusable validation summary;
- mark the validation summary as an assertive UI Automation live region;
- move focus to that summary after local Save/Post validation failures;
- keep posting actions non-default so accidental Enter does not post;
- retain native Alt+Down / F4-compatible lookup behavior where WPF controls provide it.

Interactive Windows screen-reader and 200% visual-scaling inspection remain environment-bound manual evidence. Automated CI guards the structural accessibility contract and executable keyboard semantics.

## Role-specific home boundary

The Desktop home uses a presentation persona derived from effective permissions supplied by an authenticated user context:

- Administrator
- Accountant
- Reviewer / Auditor
- Support
- neutral General state before an authenticated context is supplied

This persona affects presentation only. Server-side permission enforcement remains authoritative; the resolver does not grant, suppress or emulate API permissions.

The home deliberately shows operational priorities only. No unapproved profit, cash or management KPI calculation is introduced.

## Non-regression

Batch 4 introduces no database migration, schema change, accounting-rule relaxation, authentication bypass, authorization relocation, analyzer suppression or test-threshold reduction.
