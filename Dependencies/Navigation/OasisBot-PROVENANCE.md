# OasisBot navigation adaptation (AGPL-3.0)

Local reference: ../OasisBot-main/Botbases/RSBot.Training/Bot/NavigationManager.cs.
Reference SHA256: 39CA5C40B6B2985191B448395D847C295EFD0832FAB356CC0A18F81D491B6CB7.
The local reference is an extracted source tree, not a Git checkout; no commit is claimed.
Original repository LICENSE is GNU AGPL-3.0 and is retained in this product's LICENSE.

NavLinkGraph adapts NavigationManager.GetSemanticName, the semantic alias grouping and walk adjacency from CalculatePathToTrainingArea, and the nearest-anchor <1000m rule from GetNearestNodeId. Walk edges are bidirectional, teleport direction is kept separate in the native-validated executor. Config names/namespaces remain FunSro for plugin compatibility.

The imported approach is preferred where its data covers both endpoints. It is not a claim of wholesale replacement by the full Oasis application. Native connector checks, cancellation and fee/session guards remain; Oasis remote download and blind movement retries were not enabled. Missing Baghdad coverage is not fabricated. Original OasisBot/RSBot authorship and AGPL obligations remain applicable to the adaptation. No proprietary phBot/SBot code used.
