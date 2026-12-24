# Kestrel

**English** | [日本語](README.ja.md) | [Overview page](https://fs77u.github.io/kestrel/)

Type what you want, and Claude operates your Windows PC. Kestrel shows you how it understood the request first; once you agree, it works through to the end.

![Kestrel's bar showing its plan, with Cancel and Go ahead buttons](docs/bar-ask-en.png)

Kestrel is one small program that sits in the notification area. You can use it from its own bar, or from Claude Code as an MCP server.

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

### 1. Build and start it

There is no ready-made download. The build uses `csc.exe` from .NET Framework 4, which comes with Windows, and downloads nothing.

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

Each time you answer any question in Claude Code, the hook hands it to Kestrel on the same PC. Kestrel uses it only if the question is its own plan, word for word, and drops the rest. Nothing is sent elsewhere.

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
- **Reuses the last answer.** If the request and the screen are exactly the same as last time, it doesn't ask Claude again. This is never used for steps that can't be undone.

Time from sending the request to Claude saying it's done, on one PC with purpose-built test pages. It includes Claude writing the plan, but not the time you take to answer it:

| Task | Seconds |
|---|---|
| Set the volume to 70 and save | 1.84 |
| Book a meeting room | 1.89 |
| Move the quote card to Done | 1.90 |
| Click the fastest-moving ball | 2.15 |
| Close a notice and keep reading | 2.95 |
| Register a phone number after fixing an error | 3.39 |
| Restock the item with the lowest stock | 3.51 |
| Find and match the last number in a manual | 5.25 |
| Complete a three-screen delivery form | 6.25 |

<details>
<summary>How these were measured</summary>

Measured on December 24, 2026, with Claude Haiku. Each figure is the median of three runs, with a fresh start each time, so no earlier answer was reused. All 27 runs were right; single runs took between 1.75 and 7.23 seconds. The plan was accepted automatically. Success in everyday apps has not been measured, and nothing here has been compared with other products.

</details>

## Safety

### What Kestrel does

- Nothing is touched until you agree to the plan. With no answer for four minutes, it gives up without acting.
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
