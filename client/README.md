# Miropia client

Run `nvgt client/main.nvgt` from the checkout with the pinned NVGT runtime.
Follow [the contributor guide](../CONTRIBUTING.md) for local test setup.

The client handles input, speech and sound. The server owns gameplay state. A
local preview starts that same server in-process and connects over loopback.
`includes/` contains client scripts; `sounds/` contains the stock sound assets
and their [attribution](sounds/ATTRIBUTION.md).
