"""CPU beam decoding for the shared-embedding text research model."""
import torch
from train_text_gloss import BOS, EOS, MAX_TOKENS, PAD


@torch.no_grad()
def decode(model, source, width=4):
    if not 1 <= width <= 8:
        raise ValueError("Beam width must be between 1 and 8")
    padding = source.eq(PAD)
    memory = model.transformer.encoder(
        model.source(source) + model.position(torch.arange(source.size(1))),
        src_key_padding_mask=padding,
    ).repeat_interleave(width, 0)
    padding = padding.repeat_interleave(width, 0)
    count = source.size(0)
    scores = torch.full((count, width), -torch.inf)
    scores[:, 0] = 0
    seq = torch.full((count * width, 1), BOS, dtype=torch.long)
    done = torch.zeros(count * width, dtype=torch.bool)
    offsets = torch.arange(count)[:, None] * width
    for _ in range(MAX_TOKENS + 1):
        length = seq.size(1)
        hidden = model.transformer.decoder(
            model.target(seq) + model.position(torch.arange(length)),
            memory,
            tgt_mask=torch.ones(length, length, dtype=torch.bool).triu(1),
            memory_key_padding_mask=padding,
        )
        logits = model.output(hidden[:, -1])
        logits[:, [PAD, BOS]] = -torch.inf
        probs = logits.log_softmax(-1)
        # Completed paths retain their original score and stay in the beam.
        probs[done] = -torch.inf
        probs[done, EOS] = 0
        candidates = probs + scores.reshape(-1, 1)
        scores, indices = candidates.view(count, -1).topk(width, dim=1)
        parents = (offsets + indices // logits.size(1)).flatten()
        next_ids = indices.flatten() % logits.size(1)
        seq = torch.cat((seq[parents], next_ids[:, None]), dim=1)
        done = done[parents] | next_ids.eq(EOS)
        if done.all():
            break
    return seq[::width]
