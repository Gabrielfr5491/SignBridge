# Long-turn recognition (private research)

21 Dec 2026. This is a follow-up to the 2–5 sign experiments, motivated by the need to recognize a whole turn from camera input. It is **not** a trained natural Libras conversation translator. No production changes or redistribution of third-party landmarks or trained weights.

## Reproduction

Source: MINDS-Libras RGB ([original DOI](https://doi.org/10.5281/zenodo.2667329)), the previously selected 800 landmark clips, 20 isolated signs, 8 signers. Train/validation/test source signers are respectively 1/2/5/6, 8/10, 11/12. No test signer used for training; these test signers have been evaluated before, so all results are exploratory. Four classes were reserved as moving unknowns. Same-person sequences use real isolated clips with artificial speed changes and pauses, not conversational coarticulation, facial cues or grammar. Order combinations are hash-partitioned. Train: 1,000 composed turns of 2–12 signs + 200 frozen negatives; validation and test separately: 240 composed turns of 5–12 signs, 80 with a replaced/unknown sign, 40 real isolated unknowns and 48 frozen controls.

Using the same dependency environment as the preceding experiment, run:

```sh
python tools/train_minds_long_turn.py --data PRIVATE_LANDMARKS --conv PRIVATE_CONV --gru PRIVATE_GRU --out PRIVATE_OUTPUT --epochs 5 --count 1000
python tools/assess_minds_long_review.py --data PRIVATE_LANDMARKS --candidate PRIVATE_OUTPUT/long-turn.pt --gru PRIVATE_GRU --metrics PRIVATE_OUTPUT/metrics.json --out PRIVATE_OUTPUT/review.json
PYTHONPATH=tools python -m unittest discover -s tools/tests -p 'test_minds_long_turn.py'
```

Fine-tune the past-only convolutional CTC with previously trained recognition weights, variable duration turns and joint CTC/frame supervision. Hold the existing GRU component fixed (80/20 mixture). Select epoch and decoding parameters on validation using gloss edit error plus penalties for real unknown and frozen false positives. The old decoder and a validation-retuned old model are both comparators.

## Results

| Held-out signer test | Old model | Fine-tuned model |
|---|---:|---:|
| Exact 5–12 sign sequence | 17/240 | 22/240 |
| Gloss error (edit distance / 1,968 reference signs) | 30.18% | 25.86% |
| Exact with adjacent repeated signs | 8/97 | 12/97 |
| Real unknown isolated clips erroneously emitted | 28/40 | 36/40 |
| Frozen controls erroneously emitted | 0/48 | 0/48 |

Validation selected epoch 1 of five (107/240 exact, 11.54% GER; prior 84/240, 14.01%). Retuning baseline decoder on this validation set did not improve baseline test result. Unknown-sign failures **increased**; no promotion.

Whole-turn review: candidate's no-gate test produced 240/240 hypotheses, of which only 22 were entirely correct. All 80 mixed turns (one unknown sign) produced hypotheses. Strict agreement among the conv, GRU and ensemble accepted only 10 known turns, 4 correct; still accepted 16/40 isolated unknown controls and 2/80 mixed unknown turns. No confidence/blank-run/agreement combination met prespecified validation gate: >=90% exact precision, >=10% coverage, <=10% acceptance of both unknown categories, zero frozen false accepts. Four unit tests passed. Gate is experimental, not a production claim.

## Gap to real conversation

The visual vocabulary contains only 16 signs. A simple audit (case-folded accent-stripped alphabetic-token equality, not a linguistic annotation model) of the 127,349 VLibrasBD v2 ([source](https://doi.org/10.17632/ryj88ckjww.2)) pairs found that just one nonempty gloss string out of 127,345 consists only of these 16 terms, and none is a multi-token sequence. Only 3,964 of 1,260,184 normalized alphabetic tokens match. Therefore even better sequence recognition on MINDS cannot support unrestricted sentences. Real video sequences of continuous signing with aligned text/gloss, adequate vocabulary and signer variety, face/body context, real idle/unknown negatives, separate signers and linguistic review are still prerequisites. CAPTAR is gated; do not request access by contacting its author. UECE server blocked the download; no new corpus used. No change to the active model or public service.
