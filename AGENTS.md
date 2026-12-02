# Workbench

> Make it exist first, you can make it good later.

## Direction

- **Cloud-native.** Reuse the existing Azure infrastructure and enforce tenant isolation from day one. Workbench must work with your computer off.
- **AI-first.** Make Dot and Grok the primary way to use Workbench. Build the API around what the bots need to complete a workflow. Add a UI when a workflow calls for one.

## Verification-driven development

Build a small change, run the actual service, and use it through the same interface a caller uses. Verify the outcome with disposable data, fix what you find, and repeat the loop. For tenant-scoped changes, exercise the workflow as two tenants.

## Pull request descriptions

- **WHAT** explains what the pull request achieves.
- **WHY** explains why the change matters.
- **VERIFICATION EVIDENCE** shows the change in use. Attach screenshots, GIFs, or videos directly to the pull request description and keep those files out of Git.

## The Algorithm

Use these steps in order when designing, building, and reviewing changes.

1. **Question every requirement.** Ask what evidence or user need justifies it.
2. **Delete anything unnecessary.** Be relentless. Delete parts and steps whose need you can’t justify, and restore them when evidence shows they’re needed. As a rule of thumb, if we add things back less than 10% of the time, we’re deleting too little.
3. **Simplify and optimize.** Find the simplest way to meet the remaining requirements.
4. **Accelerate cycle time.** Measure the bottleneck and shorten the feedback loop while preserving correctness.
5. **Automate last.** Automate the process once it is necessary, simple, and fast.
