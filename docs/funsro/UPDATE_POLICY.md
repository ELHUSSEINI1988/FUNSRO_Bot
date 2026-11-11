# FunSRO Bot — repair/update policy

Adopted by user 2026-10-29: fixes are updates to this fork, not separate replacement projects. Preserve FunSro/RSBot AGPL notices and internal plugin/loader IDs.

A repair follows source review → affected regression → independent candidate → explicitly approved live trial when needed → one reviewed release/update package. Keep rollback and user data separate. Test candidates are not automatically stable releases. No automatic overwrite of a running installation, session closure, login, live Sort or Training.

Current candidate remains2.11.1 while validation is incomplete. Assign the next patch version only when a deliverable update is ready under the project's version policy; do not rename test binaries repeatedly. Include changed-file SHA256 and corresponding source. Preserve character profiles and account stores; never ship them in updates.

The implemented local signed-manifest/staging/rollback foundation is the future update path (UPDATE_ARCHITECTURE.md). Online checks remain disabled until an actual trusted endpoint and independently provisioned signing authority are approved. No fabricated URL, silent elevated updater or upstream FunSro overwrite.

Inventory Sort repair is a pending update candidate until its single approved live validation and remaining essential release checks are supported by evidence. TheOnly session/reference installation are excluded.
