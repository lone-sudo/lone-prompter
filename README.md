# Lone Prompter

A small private teleprompter and visual board for Windows 10 (version 2004 or later) and Windows 11.

- Sits at the top of the screen, under the webcam
- Asks Windows to leave it out of screen recordings and screen shares
- Never takes keyboard focus, and can be locked so clicks pass through it
- 3-second countdown, speed in words per minute, take timer
- Lines written as `[like this]` show in gold as stage directions

## Run

    powershell -ExecutionPolicy Bypass -File .\build.ps1

No installs needed: it uses the C# compiler included in Windows.

## Shortcuts (all with Ctrl+Alt)

| Key | Action |
|---|---|
| Enter | Play / pause |
| N / P | Next / previous step (or visual) |
| M | Step mode on / off |
| O | Next script |
| D / B | Down / back 3 lines |
| F / S | Faster / slower |
| R | Restart |
| E | Edit the script (reloads when you save) |
| V | Switch between script and full-window visual |
| T | Lock (click-through) / unlock |
| H | Hide / show |
| = / - | Bigger / smaller text |
| Q | Quit |

The tray icon menu does the main actions too.

## Writing scripts

One `.txt` file per video in the `scripts` folder.

    # Step title            starts a new step
    [Smile]                 cue, shown in gold
    [img: diagram.png]      shows visuals\diagram.png with this step
    ```                     code goes between these fences
    print("hello")
    ```

A line indented by 4 spaces is also treated as code. A script with code opens in step mode.

## Before your first real video

Record 10 seconds with your recorder while the prompter is open, then check that it is not in the video.
A phone or camera pointed at the screen will still see it.

## Publish

    powershell -ExecutionPolicy Bypass -File .\publish_to_github.ps1
