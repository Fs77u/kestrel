# Kestrel

**English** | [日本語](README.ja.md) | [Overview page](https://fs77u.github.io/kestrel/) | [Download](https://github.com/Fs77u/kestrel/releases/latest)

Type what you want, and Claude operates your Windows PC. Kestrel shows you how it understood the request first; once you agree, it works through to the end.

![Kestrel's bar showing its plan, with Cancel and Go ahead buttons](docs/bar-ask-en.png)

Kestrel is one small program that sits in the notification area. You can use it from its own bar, or as an MCP server from Claude Code and the chat in the Claude desktop app.

> [!WARNING]
> Kestrel controls your real mouse and keyboard, and images of your screen are sent to Anthropic. It has been tested on one PC so far. Watch it when the task matters.

## How a task runs

```mermaid
flowchart LR
    A[You type a request] --> B[Kestrel shows its plan]
    B -->|Go ahead| C[Claude reads the screen]
    B -->|Correct it| B
    C --> D[Your PC clicks and types]
    D --> E{Did it work?}
    E -->|Not sure| C
    E -->|Yes| F[Done]
```

You are asked once, before anything is touched. Steps that can't be undone, such as sending or deleting, are listed separately in the plan.

## Set up

**You need** 64-bit Windows (tested on Windows 11 only) and [Claude Code](https://code.claude.com/docs), signed in. No API key is needed; it uses your Claude plan's allowance.

### 1. Get it and start it

Download `kestrel.zip` from [Releases](https://github.com/Fs77u/kestrel/releases/latest), unzip it to a folder you'll keep, and open `kestrel.exe`. The file isn't signed, so Windows may show a warning the first time.

If you'd rather build it yourself, use the commands below. The build uses `csc.exe` from .NET Framework 4, which comes with Windows, and downloads nothing.

```powershell
git clone https://github.com/Fs77u/kestrel
cd kestrel
powershell -ExecutionPolicy Bypass -File build.ps1
.\kestrel.exe
```

### 2. Add it to Claude Code (optional)

Run this once with your own path, then open a new session.

```powershell
claude mcp add --scope user kestrel -- C:\path\to\kestrel\kestrel.exe --mcp
```

### 3. Add it to chat in the Claude desktop app (optional)

In the desktop app, open Settings → Developer → Edit Config and add this, keeping anything already in the file:

```json
{
  "mcpServers": {
    "kestrel": {
      "command": "C:\\path\\to\\kestrel\\kestrel.exe",
      "args": ["--mcp"]
    }
  }
}
```

Then quit the app completely from its icon in the notification area and open it again. Kestrel shows its plan in the bar on your PC. So far we have confirmed that the app connects and lists the tools; a full task from chat has not been tested. Chat in a browser or on a phone can't reach Kestrel directly.

### Answer from your phone (optional)

With this hook, Claude Code asks you to approve the plan as a question in the chat, so you can also answer it from your phone through Remote Control. Without it, the plan appears in the bar on your PC. Add this to `~/.claude/settings.json`, keeping anything already there:

```json
{
  "hooks": {
    "PostToolUse": [
      {
        "matcher": "AskUserQuestion",
        "hooks": [
          { "type": "command", "command": "C:\\path\\to\\kestrel\\kestrel.exe", "args": ["--answer"], "timeout": 5 }
        ]
      }
    ]
  }
}
```

Each time you answer any question in Claude Code, the hook hands it to Kestrel on the same PC. Kestrel uses it only if the question is its own plan, word for word, and drops the rest. You can answer for up to a day. If Kestrel restarts while a question is waiting, your answer still works once, and only for the same plan. Nothing is sent elsewhere.

This also works in the Code tab of the Claude desktop app. Your PC has to be on with Claude open. We tested it with a calculation in Calculator: the plan was approved on a phone, and the answer came back to the chat.

### Quit or remove

- **Quit:** right-click the icon in the notification area.
- **Remove:** run `claude mcp remove kestrel` if you added it, remove the hook from `settings.json`, then delete the folder. Kestrel doesn't add itself to startup.

When nothing is using it, Kestrel stops watching the screen after 15 seconds and wakes when you give it a task.

## Use

1. Type a request in the bar and press Enter.
2. Read the plan. Steps that can't be undone are listed separately. Choose **Go ahead**, or type a correction and press Enter.
3. Kestrel works until it is done. Type in the bar at any time to change course.

| Action | What happens |
|---|---|
| Ctrl+Alt+Space | Shows or hides the bar |
| Use the mouse or keyboard | Kestrel pauses, then resumes when you stop |
| Esc, or **Stop** | Ends the task (Esc is ignored for 1.5 seconds after you type) |
| **EN** | Switches between English, Japanese, Chinese and Korean |
| **Fast / Careful** | Switches between Claude Haiku and Claude Sonnet |

## Why it's fast

Most of the time goes to sending a screenshot and waiting for a reply, so Kestrel avoids both where it can.

- **Sends only what changed.** After the first full screenshot, Claude gets the changed area and the list of buttons and fields.
- **Runs each line as it arrives.** It doesn't wait for the whole reply.
- **Checks results on your PC.** If the expected text appears, there is no second look by Claude.
- **Reacts without asking.** Rules such as "click when it turns green" run on your PC, and moving targets are tracked up to the moment of the click.
- **Writes the whole task up front.** From Claude Code or chat, Claude sends its best guess at every step along with the plan. Once you agree, your PC runs them in a row, looks inside menus when a name isn't on screen, and asks Claude again only where the guess was wrong.
- **Reuses the last answer.** If the request and the screen are exactly the same as last time, it doesn't ask Claude again. This is never used for steps that can't be undone.

Time from sending the request to Claude saying it's done, on one PC with purpose-built test pages. It includes Claude writing the plan, but not the time you take to answer it:

| Task | Seconds |
|---|---|
| Move the quote card to Done | 1.80 |
| Set the volume to 70 and save | 1.86 |
| Book a meeting room | 1.88 |
| Register a phone number after fixing an error | 1.89 |
| Close a notice and keep reading | 2.07 |
| Click the fastest-moving ball | 2.21 |
| Restock the item with the lowest stock | 2.99 |
| Find and match the last number in a manual | 5.59 |
| Complete a three-screen delivery form | 6.02 |

<details>
<summary>How these were measured</summary>

Measured on December 25, 2026, with Claude Haiku on one development PC, using purpose-built test pages. Each figure is the median of three runs. All 27 runs were right, taking 1.69 to 6.18 seconds each. The plan was accepted automatically, so the wait for your reply isn’t included. We haven’t measured success rates in everyday apps.

</details>

### Compared with other tools

Seconds from request to answer for eight small jobs in apps that come with Windows.

With Claude Haiku:

| Task | Kestrel | [Windows-MCP](https://github.com/CursorTouch/Windows-MCP) | [Terminator](https://github.com/mediar-ai/terminator) |
|---|---|---|---|
| Multiply two numbers in Calculator | 3.3 | 34.0 | 25.4 |
| Convert a number to hex in Calculator | 4.8 | 25.9 | Failed (0 of 2) |
| Flip a picture in Paint and save it | 6.8 | 23.7 | Failed (0 of 2) |
| Resize a picture in Paint and save it | 7.6 | 31.1 | Failed (0 of 2) |
| Draw a red rectangle in Paint and save it | 5.8 | 27.4 | Failed (0 of 2) |
| Look up the screen-off time in Settings | 9.7 | 27.4 | Failed (0 of 2) |
| Look up the screen resolution in Settings | 4.6 | 4.6 | 19.9 |
| Enter text in Character Map | 3.5 | 18.4 | Failed (0 of 2) |

With Claude Opus 5.6:

| Task | Kestrel | Computer use |
|---|---|---|
| Multiply two numbers in Calculator | 3.4 | 6.3 |
| Convert a number to hex in Calculator | 4.8 | 10.9 |
| Flip a picture in Paint and save it | 4.7 | 9.3 |
| Resize a picture in Paint and save it | 7.1 | 14.7 |
| Draw a red rectangle in Paint and save it | 5.9 | 7.0 |
| Look up the screen-off time in Settings | 6.3 | 10.0 |
| Look up the screen resolution in Settings | 4.9 | 8.8 |
| Enter text in Character Map | 4.5 | 4.7 |

<details>
<summary>How these were compared</summary>

Measured on December 24 and 25, 2026, on one PC. We make Kestrel, and we chose the tasks. Figures are medians of three runs; Terminator ran twice per task and was stopped after 150 seconds. We used Terminator’s default settings. In several failed runs it lost track of the app’s window partway through. This PC had always-on-top windows, including Kestrel’s own, which may have affected it, so results may differ on other PCs. The app was already open before each request, so opening it isn’t included. Every tool got the same request and had to work through the app’s screen. Each run started a new conversation, except computer use: it ran in one ongoing conversation, so it could remember where things were, and its times leave out reading the request. We repeated one computer use run because another window covered the value it needed. Kestrel remembers what’s inside menus for 10 minutes, so repeat runs can be faster, and its built-in guide includes an example of drawing a shape.

</details>

## Safety

### What Kestrel does

- Nothing is touched until you agree to the plan. With no answer for four minutes, it gives up without acting.
- For 30 seconds after a task ends, a follow-up can continue without asking again, but only with steps that can be undone.
- An MCP client that supports elicitation is sent the same plan, so you can answer there or in the bar, whichever comes first. The wait is then up to 25 minutes. Closing the question doesn't count as a yes. The Claude desktop app dismisses these questions without showing them; use the hook above there.
- With the hook, your answer goes from Claude Code to Kestrel, not through Claude. Changed wording, changed choices, and answers started from a shell are ignored. This guards against Claude approving its own plan by mistake; it can't stop other malicious software on your PC.
- Sending, publishing, buying, deleting, account changes, consent, final confirmation and commands are allowed only if that kind was in the plan. Anything else is skipped and reported at the end. Your PC makes this check, separately from Claude.
- In tasks with irreversible steps, Kestrel stops if a field changes between Claude reading it and the click, for example if a page swaps the recipient. It can't tell whether the original value was right, or catch a change made by the click itself.
- Password fields are never filled in. Apps listed under `privateApps` are always blacked out. Edit the list in `settings.json`, next to `kestrel.exe`, using process names without `.exe`, such as `"bitwarden"`, then restart Kestrel.

### What to watch out for

- The check on irreversible steps covers the *kind* of step, judged from button names and on-screen text. It can miss things.
- Text on a web page can try to give Claude instructions. The check on irreversible steps limits the damage but doesn't prevent this, so don't use Kestrel on pages you don't trust.
- Requests that spell out the action itself, such as "scroll down" or "click OK", run without a plan.

### What leaves your PC

- From Claude Code, apps not yet used in the task are blacked out in screenshots. From Kestrel's own bar they are not: everything visible is sent, including other tabs and notifications.
- `logs/kestrel.log` stays on your PC. It hides typed text but keeps your requests and the names of clicked buttons. It is deleted at startup once it passes 2 MB.

## Limits

It works on one monitor at a time and can't operate windows opened as administrator. While one of those is in front, Windows blocks Kestrel's mouse and keyboard entirely; click another window once to continue. When several moving objects share the same color and size, Kestrel follows each one separately, but it stops rather than guess if they overlap and it can't tell them apart afterwards. Background windows support only basic clicks, typing and scrolling. Source comments, tests and the instructions sent to Claude are in Japanese.

## Development

`build.ps1` builds the app, and `test/deal.ps1` tests the agreement rules without touching the screen. The other tests in `test/` move the real mouse, need Git Bash, Node.js and Chrome, and must run one at a time.

## Credits

Not an official Anthropic product, and unrelated to the Kestrel web server in ASP.NET Core. The bar's shape follows [cmdk](https://github.com/dip/cmdk), its colors [Radix Colors](https://github.com/radix-ui/colors), its icons [Lucide](https://github.com/lucide-icons/lucide), and its finer details [Jakub's Skills](https://github.com/jakubkrehel/skills). Their licenses are in [`licenses/`](licenses). Kestrel itself is under the [MIT License](LICENSE).
