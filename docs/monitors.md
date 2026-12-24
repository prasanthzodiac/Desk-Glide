# Tested monitors

DeskGlide switches a monitor's input over DDC/CI. Most monitors with DDC/CI turned on in their menu can do it, but not all, and few makers say so. This list is from people who tried.

| Monitor | Switches there and back | Brightness | Speaker volume | Inputs used | Notes |
|---|---|---|---|---|---|
| MSI MAG 275QF X30 | yes | yes | yes | DisplayPort, HDMI 1 | |

**Is yours missing?** In DeskGlide open **Monitor**, click **Check my monitor**, then **Try a switch** and **Copy the result**. Paste it into a [new report](https://github.com/prasanthzodiac/Desk-Glide/issues/new?template=monitor.md). The result has the monitor's model, what it answered, your Windows version and your graphics card, no names of PCs or people. Monitors that don't work are just as useful to know.

## If it doesn't work

- Turn on **DDC/CI** in the monitor's own menu. Some makers hide it under "System", "Other" or "Setup".
- Set the input to **manual** instead of auto, if the menu has that.
- A dock, an adapter, a splitter or a KVM switch in between can block DDC/CI. Try a direct cable on both PCs.
- Some monitors, several of LG's among them, are known to need their maker's own command to switch the input. DeskGlide doesn't send those.
