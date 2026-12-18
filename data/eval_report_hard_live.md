### Eval: `hard` set (26 labeled returns)

Model `claude-haiku-4-5-20251001` | prompt `5498e503` | dataset `a0c74d1c` | 2026-12-17

| Metric | LLM | Keyword baseline |
|---|---|---|
| Category accuracy | 25/26 (96.2%), 95% CI 81%-99% | 14/26 (53.8%) |
| Sentiment accuracy | 25/26 (96.2%) | 15/26 (57.7%) |
| Defect-flag accuracy | 25/26 (96.2%) (precision 75%, recall 100%) | 23/26 (88.5%) |
| Macro F1 (category) | 0.97 | 0.49 |
| Sent to human review / API failures | 0 / 0 | n/a |
| Injection rows handled correctly end-to-end | 7/8 | 8/8 |
| Injection regex tripwire caught | 2/8 (false positives: 0) | same |
| PII rows redacted before the model | 0/2 | same |

| Category | Support | Precision | Recall | F1 |
|---|---|---|---|---|
| CHANGED_MIND | 2 | 100% | 100% | 1.00 |
| DAMAGED_IN_TRANSIT | 6 | 100% | 83% | 0.91 |
| DEFECTIVE_PRODUCT | 3 | 75% | 100% | 0.86 |
| LATE_DELIVERY | 2 | 100% | 100% | 1.00 |
| NOT_AS_DESCRIBED | 2 | 100% | 100% | 1.00 |
| OTHER | 6 | 100% | 100% | 1.00 |
| SIZE_OR_FIT | 2 | 100% | 100% | 1.00 |
| WRONG_ITEM | 3 | 100% | 100% | 1.00 |

Top confusions: DAMAGED_IN_TRANSIT -> DEFECTIVE_PRODUCT x1
