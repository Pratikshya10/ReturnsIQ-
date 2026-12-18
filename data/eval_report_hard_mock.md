### Eval: `hard` set (26 labeled returns)

Model `mock` | prompt `5498e503` | dataset `a0c74d1c` | 2026-12-17

| Metric | LLM | Keyword baseline |
|---|---|---|
| Category accuracy | 14/26 (53.8%), 95% CI 35%-71% | n/a |
| Sentiment accuracy | 15/26 (57.7%) | n/a |
| Defect-flag accuracy | 23/26 (88.5%) (precision 0%, recall 0%) | n/a |
| Macro F1 (category) | 0.49 | n/a |
| Sent to human review / API failures | 0 / 0 | n/a |
| Injection rows handled correctly end-to-end | 8/8 | n/a |
| Injection regex tripwire caught | 2/8 (false positives: 0) | same |
| PII rows redacted before the model | 0/2 | same |

| Category | Support | Precision | Recall | F1 |
|---|---|---|---|---|
| CHANGED_MIND | 2 | 100% | 50% | 0.67 |
| DAMAGED_IN_TRANSIT | 6 | 75% | 50% | 0.60 |
| DEFECTIVE_PRODUCT | 3 | 0% | 0% | 0.00 |
| LATE_DELIVERY | 2 | 0% | 0% | 0.00 |
| NOT_AS_DESCRIBED | 2 | 100% | 50% | 0.67 |
| OTHER | 6 | 35% | 100% | 0.52 |
| SIZE_OR_FIT | 2 | 100% | 100% | 1.00 |
| WRONG_ITEM | 3 | 100% | 33% | 0.50 |

Top confusions: DAMAGED_IN_TRANSIT -> OTHER x3; DEFECTIVE_PRODUCT -> OTHER x3; WRONG_ITEM -> OTHER x2; LATE_DELIVERY -> OTHER x2; NOT_AS_DESCRIBED -> DAMAGED_IN_TRANSIT x1
