# Keep field labels and purchase controls usable at enlarged text sizes

Status: Accepted, documenting existing behavior.

Use a shared opaque neutral fill for the floating label and native input so the label can
interrupt the control border. Inputs and textareas need a nonempty placeholder to expose
empty values to CSS. Select labels stay raised. Use the compact variant for short labels.
Use rem-based thresholds so enlarging text moves labels into normal flow before they overlap
values or adjacent fields. Preserve separate focus outlines for links and buttons.

In purchasing, keep inline-size containment away from the masked inputs and the charge type/name
pair. Chromium has collapsed the input when its mask clears and dropped the select layout
when the conditional name field appears. Track the separate keyboard-mode input remount in
[issue #245](https://github.com/mcunille/Workbench/issues/245).

Let the rail return to normal flow on short or zoomed screens. Keep action boundaries more
visible than decorative separators. Use neutral elevation around inventory photos so the
surrounding surfaces do not tint them. The collection grid and compact list share the same
records and link behavior. Short forms and saved records share a content geometry, including
at narrow widths where stored values and private drafts must stay readable. Keep sign-in
color on the top edge and the form neutral.

Implementation owners are [floating fields](../../src/Workbench.Client/src/FloatingField.tsx),
[floating-field styles](../../src/Workbench.Client/src/floating-field.css),
[purchase styles](../../src/Workbench.Client/src/features/purchasing/purchasing.css),
and [application styles](../../src/Workbench.Client/src/styles.css).
