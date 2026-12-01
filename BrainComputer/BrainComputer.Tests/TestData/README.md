# Test data

Files copied from the G-Node repository
[NeuralEnsemble/ephy_testing_data](https://gin.g-node.org/NeuralEnsemble/ephy_testing_data), folder `biocam/`,
licensed under the [Open Data Commons Open Database License (ODbL)](https://opendatacommons.org/licenses/odbl/).

| File | Format | Content | Provided by |
|---|---|---|---|
| `biocam_hw3.0_fw1.6.brw` | BRW 3.x (BrainWave 4) | 6×6 electrodes of a 64×64 chip, 1 s | Alessia Polito, Valter Tucci, Robert Wolff (IIT, Genoa); cut by Robert Wolff and Alessio Paolo Buccino |
| `biocam_hw3.0_fw1.7.0.12_raw.brw` | BRW 4.x (BrainWave 5), uncompressed `Raw` | first 100 electrodes, 5000 frames | Alessia Polito, Valter Tucci, Robert Wolff (IIT, Genoa); cut by Robert Wolff |
| `BioCAM_BrainWave5_HW_3.0_FW_1.7.brw` | BRW 4.x (BrainWave 5), `EventsBasedSparseRaw` (compressed) | full chip | Baptiste Grimaud, Fabienne Pierre, Brigitte Potier, François Treussart (LuMIn, ENS Paris-Saclay) |
| `version_100.brw` | BRW 3.x, `Raw` as T×W matrix | synthetic, 8×8 electrodes, 1000 samples, value = sample·64 + channel | Heberto Mayorquin |
| `version_101.brw` | BRW 3.x, `Raw` as N×1 array | same as above | Heberto Mayorquin |

Format specifications: 3Brain, "BRW v3.x / BXR v2.x" (v1.2.0) and "BRW v4.x / BXR v3.x / BCMP v1.x" (v1.1.3),
available in the same repository.
