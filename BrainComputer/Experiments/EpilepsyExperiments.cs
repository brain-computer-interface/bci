using System.Globalization;
using CultureTraining.Seizures;
using DeviceSimulator;

namespace Experiments
{
    /// <summary>The experiments of the epilepsy protocol: phase 0 calibration, phase 1 trigger, phase 2 abort, phase 3 chronic.</summary>
    public static class EpilepsyExperiments
    {
        private static readonly ResponsiveSettings Light = new() { TriggerMs = 100, Kind = StimulusKind.InhibitoryOnly, Site = StimulusSite.Whole };

        /// <summary>All of them, by name.</summary>
        public static IEnumerable<Experiment> All => new[]
        {
            new Experiment("seizure-nmda", "Phase 0: slow excitation (NMDA ratio) × inhibition × depression; 4 cultures × 1 min.", r => SeizureExperiments.BurstGrid("nmda",
                from inh in new[] { -5.0, -2 } from use in new[] { 0.6, 0.3 } from ratio in new[] { 0.0, 0.05, 0.1, 0.2, 0.4 }
                select new CultureSettings { InhibitoryWeight = inh, DepressionUse = use, NmdaRatio = ratio, Plasticity = PlasticityRule.None },
                new[] { 1, 2, 3, 4 }, 60_000, cs => Format("inh {0,3} use {1:0.0} nmda {2:0.00}", cs.InhibitoryWeight, cs.DepressionUse, cs.NmdaRatio), r.Line)),
            new Experiment("seizure-nmda2", "Phase 0: NMDA ratio × time constant × depression; 4 cultures × 1 min.", r => SeizureExperiments.BurstGrid("nmda2",
                from use in new[] { 0.6, 0.3 } from tau in new[] { 100.0, 200 } from ratio in new[] { 0.4, 0.6, 0.8 }
                select new CultureSettings { DepressionUse = use, NmdaTauMs = tau, NmdaRatio = ratio, Plasticity = PlasticityRule.None },
                new[] { 1, 2, 3, 4 }, 60_000, cs => Format("use {0:0.0} tau {1,3} nmda {2:0.00}", cs.DepressionUse, cs.NmdaTauMs, cs.NmdaRatio), r.Line)),
            new Experiment("seizure-gaba", "Phase 0: slow inhibition (GABA ratio) × its time constant × fast inhibition, NMDA 0.6; 4 cultures × 1 min.", r => SeizureExperiments.BurstGrid("gaba",
                from inh in new[] { -5.0, -10 } from tau in new[] { 20.0, 50 } from ratio in new[] { 0.0, 0.5, 1, 2, 4 }
                select new CultureSettings { InhibitoryWeight = inh, NmdaRatio = 0.6, NmdaTauMs = 200, GabaRatio = ratio, GabaTauMs = tau, Plasticity = PlasticityRule.None },
                new[] { 1, 2, 3, 4 }, 60_000, cs => Format("inh {0,3} gtau {1,2} gaba {2:0.0}", cs.InhibitoryWeight, cs.GabaTauMs, cs.GabaRatio), r.Line)),
            new Experiment("seizure-gaba2", "Phase 0: the Dravet-like series, GABA ratio 0.5–2; 8 cultures × 2 min.", r => SeizureExperiments.BurstGrid("gaba2",
                from ratio in new[] { 0.5, 0.75, 1.0, 1.25, 1.5, 2 } select SeizureExperiments.Epileptic(ratio),
                Enumerable.Range(1, 8).ToArray(), 120_000, cs => Format("gaba {0:0.00}", cs.GabaRatio), r.Line)),
            new Experiment("seizure-trigger", "Phase 1: how well a burst lasting D ms foretells an SLE; mild and severe, 8 cultures × 5 min.",
                r => SeizureExperiments.Trigger(new[] { 1.0, 0.5 }, r.Line)),
            new Experiment("seizure-abort", "Phase 2: electrical and inhibitory trains at the trigger, stimulated against sham; severe, 8 cultures × 10 min.", r =>
            {
                var basic = new ResponsiveSettings { TriggerMs = 100 };
                SeizureExperiments.AbortGrid("abort severe (gaba 0.5)", SeizureExperiments.Epileptic(0.5), new (string, ResponsiveSettings)[]
                {
                    ("electrical ×1 active", basic),
                    ("electrical ×5 @10ms active", basic with { Pulses = 5 }),
                    ("electrical ×1 whole", basic with { Site = StimulusSite.Whole }),
                    ("inhibitory ×1 active", basic with { Kind = StimulusKind.InhibitoryOnly }),
                    ("inhibitory ×5 @10ms active", basic with { Kind = StimulusKind.InhibitoryOnly, Pulses = 5 }),
                    ("inhibitory ×10 @20ms whole", basic with { Kind = StimulusKind.InhibitoryOnly, Pulses = 10, PulseIntervalMs = 20, Site = StimulusSite.Whole }),
                }, 8, 600_000, r.Line);
            }),
            new Experiment("seizure-light", "Phase 2: optogenetic-like light trains of 300 ms and 1 s; severe, 8 cultures × 10 min.", r =>
                SeizureExperiments.AbortGrid("light severe (gaba 0.5)", SeizureExperiments.Epileptic(0.5), new (string, ResponsiveSettings)[]
                {
                    ("light 300 ms (2 ms pulses)", Light with { Pulses = 150, PulseIntervalMs = 2 }),
                    ("light 1 s (5 ms pulses)", Light with { Pulses = 200, PulseIntervalMs = 5 }),
                    ("light 1 s (2 ms pulses)", Light with { Pulses = 500, PulseIntervalMs = 2 }),
                }, 8, 600_000, r.Line)),
            new Experiment("seizure-windows", "Phase 2 by the truth: excitatory spikes in windows up to 8 s after the trigger, stimulated against sham (the rebound).", r =>
            {
                var basic = new ResponsiveSettings { TriggerMs = 100 };
                SeizureExperiments.WindowGrid("windows severe (gaba 0.5)", SeizureExperiments.Epileptic(0.5), new (string, ResponsiveSettings)[]
                {
                    ("electrical ×1 active", basic),
                    ("inhibitory ×10 @20ms whole", Light with { Pulses = 10, PulseIntervalMs = 20 }),
                    ("light 300 ms", Light with { Pulses = 150, PulseIntervalMs = 2 }),
                    ("light 1 s", Light with { Pulses = 200, PulseIntervalMs = 5 }),
                }, 8, 600_000, r.Line);
            }),
            new Experiment("seizure-taper", "Phase 2: light dimmed out over 0.3–3 s instead of switched off; does the rebound go?", r =>
            {
                ResponsiveSettings light = Light with { PulseIntervalMs = 2 };
                SeizureExperiments.WindowGrid("taper severe (gaba 0.5)", SeizureExperiments.Epileptic(0.5), new (string, ResponsiveSettings)[]
                {
                    ("light 300 ms, off", light with { Pulses = 150 }),
                    ("light 300 ms, taper 300", light with { Pulses = 150, TaperMs = 300 }),
                    ("light 300 ms, taper 1000", light with { Pulses = 150, TaperMs = 1000 }),
                    ("light 300 ms, taper 3000", light with { Pulses = 150, TaperMs = 3000 }),
                    ("light 1 s, taper 3000", light with { Pulses = 500, TaperMs = 3000 }),
                }, 8, 600_000, r.Line);
            }),
            new Experiment("seizure-chronic-electrical", "Phase 3: electrical trains on the whole array at every trigger for 2 h, against yoked and none; severe, STDP 0.03, 12 cultures a group.",
                r => SeizureExperiments.Chronic("elec", SeizureExperiments.Plastic(0.5, 0.03),
                    new ResponsiveSettings { TriggerMs = 100, Site = StimulusSite.Whole, Kind = StimulusKind.Electrical }, 12, 4, 30 * 60000, 5 * 60000, r.Line)),
            new Experiment("seizure-chronic-light", "Phase 3: 300 ms light at every trigger for 2 h, against yoked and none; severe, STDP 0.03, 12 cultures a group.",
                r => SeizureExperiments.Chronic("light", SeizureExperiments.Plastic(0.5, 0.03),
                    Light with { Pulses = 150, PulseIntervalMs = 2 }, 12, 4, 30 * 60000, 5 * 60000, r.Line)),
        };

        private static string Format(string format, params object[] args) => string.Format(CultureInfo.InvariantCulture, format, args);
    }
}
