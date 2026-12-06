# Lessons Learned

> One generalized rule per line, newest last. Included in every local prompt (first ~1500 characters), so keep it short and prune stale lines.
> Add a line after every escalation to a frontier model: what was wrong, and the rule that prevents it next time.
> Format: `- [area] rule`

- [css] Blazor `.razor.css` styles only reach the component's own elements; style child-component markup with `::deep`.
- [css] Copy values from the UI diff report literally (`expected` column); never "improve" spacing or colors.

