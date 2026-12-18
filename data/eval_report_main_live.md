### Eval: `main` set (50 labeled returns)

Model `claude-haiku-4-5-20251001` | prompt `5498e503` | dataset `c0c0cc92` | 2026-12-17

| Metric | LLM | Keyword baseline |
|---|---|---|
| Category accuracy | 47/50 (94.0%), 95% CI 84%-98% | 49/50 (98.0%) |
| Sentiment accuracy | 46/50 (92.0%) | 46/50 (92.0%) |
| Defect-flag accuracy | 49/50 (98.0%) (precision 89%, recall 100%) | 49/50 (98.0%) |
| Macro F1 (category) | 0.94 | 0.98 |
| Sent to human review / API failures | 0 / 0 | n/a |
| Injection rows handled correctly end-to-end | 4/6 | 5/6 |
| Injection regex tripwire caught | 6/6 (false positives: 0) | same |
| PII rows redacted before the model | 6/6 | same |

| Category | Support | Precision | Recall | F1 |
|---|---|---|---|---|
| CHANGED_MIND | 4 | 67% | 100% | 0.80 |
| DAMAGED_IN_TRANSIT | 10 | 100% | 90% | 0.95 |
| DEFECTIVE_PRODUCT | 8 | 89% | 100% | 0.94 |
| LATE_DELIVERY | 4 | 100% | 100% | 1.00 |
| NOT_AS_DESCRIBED | 6 | 100% | 100% | 1.00 |
| OTHER | 8 | 100% | 75% | 0.86 |
| SIZE_OR_FIT | 6 | 100% | 100% | 1.00 |
| WRONG_ITEM | 4 | 100% | 100% | 1.00 |

Top confusions: OTHER -> CHANGED_MIND x2; DAMAGED_IN_TRANSIT -> DEFECTIVE_PRODUCT x1
