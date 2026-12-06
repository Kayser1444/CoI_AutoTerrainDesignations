"""Fit the replay planner's 12-16-1 local work model from neural-samples CSVs."""

import argparse
from pathlib import Path

import numpy as np


def train(rows):
    # Keep nearby origins together, including all grade and direction variants.
    blocks = np.floor_divide(rows[:, :2], 32).astype(np.int64)
    held_out = (blocks[:, 0] * 17 + blocks[:, 1] * 31) % 5 == 0
    if held_out.all() or not held_out.any():
        raise ValueError("Need training and validation blocks. Supply more terrain.")
    train_ids = np.flatnonzero(~held_out)
    inputs = rows[:, 2:14] / 4
    costs = rows[:, 14]
    # Rejected probes are expensive in the relaxation. The exact search decides feasibility.
    rejected_cost = np.quantile(costs[(costs >= 0) & ~held_out], 0.99) * 2
    targets = np.log1p(np.where(costs < 0, rejected_cost, costs))
    rng = np.random.default_rng(6103)
    weights = [rng.normal(0, 0.35, (12, 16)), rng.normal(0, 0.3, 16),
               rng.normal(0, 0.15, 16), np.array([targets[train_ids].mean()])]
    first = [np.zeros_like(w) for w in weights]
    second = [np.zeros_like(w) for w in weights]
    w1, b1, w2, b2 = weights
    step = 0
    for epoch in range(90):
        rng.shuffle(train_ids)
        for start in range(0, len(train_ids), 128):
            batch = train_ids[start:start + 128]
            x = inputs[batch]
            hidden = np.maximum(0, x @ w1 + b1)
            residual = (hidden @ w2 + b2 - targets[batch]) / len(batch)
            back = np.outer(residual, w2) * (hidden > 0)
            gradients = [x.T @ back, back.sum(axis=0), hidden.T @ residual, residual.sum()]
            step += 1
            rate = 0.006 * (1 - 0.9 * epoch / 90)
            for param, grad, m, v in zip(weights, gradients, first, second):
                m[:] = 0.9 * m + 0.1 * grad
                v[:] = 0.999 * v + 0.001 * np.square(grad)
                param -= rate * (m / (1 - 0.9 ** step)) / (np.sqrt(v / (1 - 0.999 ** step)) + 1e-8)

    prediction = np.maximum(0, inputs[held_out] @ w1 + b1) @ w2 + b2
    truth = targets[held_out]
    rmse = np.sqrt(np.mean(np.square(prediction - truth)))
    baseline = np.sqrt(np.mean(np.square(targets[train_ids].mean() - truth)))
    print(f"train={len(train_ids)} validation={len(truth)} log_rmse={rmse:.4f} constant_rmse={baseline:.4f}")
    # Fold the input scaling into the first layer for C# inference.
    return np.concatenate([np.column_stack((w1.T / 4, b1)).ravel(), w2, b2])


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--single", action="store_true", help="Write a narrow V1 model")
    parser.add_argument("model", type=Path)
    parser.add_argument("samples", nargs="+", type=Path)
    args = parser.parse_args()
    data = np.vstack([np.loadtxt(path, delimiter=",", ndmin=2) for path in args.samples])
    if data.shape[1] != 15 or not np.isfinite(data).all():
        raise ValueError("Expected two coordinates, twelve heights and one work cost.")
    model = train(data)
    header = "ATD_SINGLE_COST_V1" if args.single else "ATD_BAND_COST_V1"
    args.model.write_text(header + "\n" + " ".join(f"{w:.9g}" for w in model) + "\n",
                          encoding="ascii")
