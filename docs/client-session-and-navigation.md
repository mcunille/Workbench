# Preserve editor ownership across browser and session transitions

Browser history entries and mounted editor views have separate identities. Same-path history
entries can have different collection origins. Publish their entry metadata without remounting
the view or clearing its unsaved-change guard. Tag native fragment entries so guarded
Back and Forward retain the correct history distance. After confirmed creation, replace the
current URL so the same editor keeps its receipt and recovery state. Restore collection scroll
after rendering the retained rows because native restoration can run before they mount.

Keep collection, archive, gem traversal and export state in memory owned by the authenticated
application. Sign-out or access loss discards that owner. Browser storage and durable file
caches would outlive that boundary.

Collection and archive maintain separate traversals. A query change restarts its traversal.
An edit, archive, or restore can change search membership and page boundaries, so invalidate the
affected traversal even after an uncertain response. Keep the query and view preference. Restore
position on ordinary read-only returns. Keep query text out of history state and deliberate logs.

Clear protected UI immediately on access loss. Refresh only the claims after a successful role
change so the editor can preserve its saved feedback. A refresh cannot supersede an active
sign-in or sign-out. For service administration, antiforgery belongs to the admin identity,
independent of tenant cookies. Reset the cached token on reauthentication because session
loss can precede the next identity request. An editor restored under a new admin session must
recheck both concurrency baselines before writing. Accept review results only for their
original account, mounted view, and session. Start publication recovery at mount or session
restoration, then leave subsequent checks to explicit user actions.

Read and remove recovery and invitation tokens at application startup. React Strict Mode can
replay initializers after the URL has already been scrubbed.

Keep the appearance control mounted while the account disclosure is hidden so its subscription
stays active. Keep the disclosure mounted when focus enters a confirmation dialog so the dialog
can return focus to its invoking account action.

Implementation owners are [navigation](../src/Workbench.Client/src/useNavigation.ts),
[the shell](../src/Workbench.Client/src/App.tsx),
[tenant authentication](../src/Workbench.Client/src/features/auth/AuthContext.tsx),
[service-admin requests](../src/Workbench.Client/src/api/serviceAdmin.ts),
[gem editing](../src/Workbench.Client/src/features/serviceAdmin/GemEditor.tsx),
[publication review](../src/Workbench.Client/src/features/serviceAdmin/GemReview.tsx), and
[client startup](../src/Workbench.Client/src/main.tsx).
