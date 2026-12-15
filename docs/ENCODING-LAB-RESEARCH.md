# Encoding Lab research — frozen scope
Base: accepted selective 4.2 port 3a38350f9e989648650b28e7ea9cdbd7fa5bb940. Branch test/encoding-lab-research; never merge or release without owner acceptance.
- P01 Native SDR/HDR VMAF v1: pinned Netflix source 300d98af79af906813bb8edc048fea704251cd50, zimg-enabled Windows helper; explicit PQ/HLG colorimetry; no SDR conversion or silent fallback; native model and frame-mean reporting. Test genuine HDR.
- P02 VFR: preserve decoded frame timestamps in samples and encoded output; verify timeline and frame count, score by presentation index, actual sample durations. Report temporal metric limitations. No CFR fallback.
- P03 External source/encoded comparison: same content, audited timestamps and alignment, local files only; separate from estimate/search. HDR display heatmap and full-file/short sample modes after core validation.
- P04 rate controls VBR/CBR/BPP, parameter matrix AQ/Lookahead/HQ/UHQ/B frames, no silent route changes.
- P05 grain synthesis and local specular/high-frequency detail metrics; visual confirmation, not a single VMAF score.
- P06 batch sample library, low-percentile scores, speed/bitrate/size Pareto curve, report for FGS and dotOrcA; no automatic project code change.
- P07 consolidated RTX 4080/T600 acceptance. No network workflows, AI, user-facing CLI or production integration. Optional local helper under tools/vmaf. HDR grain analysis/map presentation explicitly pending.
