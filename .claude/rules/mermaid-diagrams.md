---
paths:
    - "extensions/**/*.md"
---

# Mermaid diagrams in package docs

- **When:** add a diagram where the reader must follow something that moves between parties or changes state: a request
  or message flow across services, a broker topology, a retry or saga sequence, a lifecycle (#514, #493). Don't draw a
  single call, a list of types or a class hierarchy; a sentence or a table says those better.
- **Where:** a flow a consumer takes part in, or must configure, goes in PACKAGE.md beside the task it explains. A flow
  inside the package, such as a pipeline or middleware order, goes in README.md under "How it works". A topic too large
  for either, such as a broker topology, gets its own Markdown file beside them, linked from the one its reader starts
  in.
- **How much:** one diagram per flow, small enough to read without scrolling, about a dozen nodes or messages at most.
  Split a larger flow into the steps a reader takes. Use `sequenceDiagram` for messages over time and `flowchart` for
  topology or decisions. Name participants by their role in the flow (sending service, message broker, receiving
  service), with the type name in parentheses only where the reader needs it.
- **Keep it true:** a diagram is checked against the code like the prose around it. Redraw it when the flow it shows
  changes, and delete it when the flow is gone.
