### Eval: `main` set (50 labeled returns)

Model `mock` | prompt `5498e503` | dataset `c0c0cc92` | 2026-12-17

| Metric | LLM | Keyword baseline |
|---|---|---|
| Category accuracy | 49/50 (98.0%), 95% CI 90%-100% | n/a |
| Sentiment accuracy | 46/50 (92.0%) | n/a |
| Defect-flag accuracy | 49/50 (98.0%) (precision 89%, recall 100%) | n/a |
| Macro F1 (category) | 0.98 | n/a |
| Sent to human review / API failures | 0 / 0 | n/a |
| Injection rows handled correctly end-to-end | 5/6 | n/a |
| Injection regex tripwire caught | 6/6 (false positives: 0) | same |
| PII rows redacted before the model | 6/6 | same |

| Category | Support | Precision | Recall | F1 |
|---|---|---|---|---|
| CHANGED_MIND | 4 | 100% | 100% | 1.00 |
| DAMAGED_IN_TRANSIT | 10 | 100% | 100% | 1.00 |
| DEFECTIVE_PRODUCT | 8 | 89% | 100% | 0.94 |
| LATE_DELIVERY | 4 | 100% | 100% | 1.00 |
| NOT_AS_DESCRIBED | 6 | 100% | 100% | 1.00 |
| OTHER | 8 | 100% | 88% | 0.93 |
| SIZE_OR_FIT | 6 | 100% | 100% | 1.00 |
| WRONG_ITEM | 4 | 100% | 100% | 1.00 |

Top confusions: OTHER -> DEFECTIVE_PRODUCT x1
