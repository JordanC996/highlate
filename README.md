<img src="images/icon.png" width="72" alt="">

# Highlate

Select English text in any Windows program, and its Italian translation appears next to the mouse.

Your PC does the translation, even offline: it is free, and the text never leaves your computer. If you like, you can connect an AI, which handles idioms better and explains why a sentence is written the way it is.

<img src="images/popup.png" width="534" alt="The Highlate popup: the translation of “belly up”, a question about the phrase, and the AI's answer in Italian">

Highlate is made for Italian speakers, so its menus and windows are in Italian.

## How to use it

| To do this | Do that |
|---|---|
| Turn it on or off | Click the icon near the clock, or press **Ctrl+Alt+T**. Blue is on, grey is off |
| Translate | Select text with the mouse |
| Get a better translation from the AI | Press **Ctrl+Alt+C**, even when the icon is grey |
| Ask the AI about the text | Click the speech bubble in the popup |
| Copy the translation | Click the copy symbol in the popup |
| Change the settings | Right-click the icon |

## Which AI you can connect

This is optional: translation works without it.

- **A plan you already pay for:** ChatGPT, or Claude through Claude Code installed on your PC.
- **An API key:** OpenAI, Claude, Gemini, Mistral or OpenRouter.
- **An AI on your own PC:** Ollama or LM Studio.

<img src="images/first-start.png" width="450" alt="The first-start window, in Italian, with four choices: this PC only, my plan, an API key, an AI on this PC">

## Privacy

- **Without an AI,** no text leaves your computer.
- **With an online AI,** your text goes to the service you chose when you ask for a better translation or ask a question. A question also sends a few sentences around the selection. If you turn on “Usa l'AI per ogni selezione” (use the AI for every selection), everything you select is sent.
- **API keys** stay on your PC, encrypted for your Windows account.
- **In terminals and password managers,** Highlate does nothing. You can edit the list from the menu, under “Programmi esclusi…” (excluded programs).

To read the selected text, Highlate copies it to the clipboard, then puts back what was there before.

## Install

You need 64-bit Windows 10 (version 1903 or later) or Windows 11.

There is no download yet: it will come with the first release. Until then you can build the installer yourself. Download this repository and run this in its folder:

```powershell
powershell -ExecutionPolicy Bypass -File build.ps1
```

This creates `dist\Highlate-setup.exe`. You need nothing else: the compiler comes with Windows, and the first run downloads Inno Setup, which makes the installer.

## Status

This is version 0.1.0, and it is brand new. It only translates from English to Italian. So far it has been tried on one Windows 10 PC. Signing in with ChatGPT, API keys and local models have only been tested against a simulated service, not with a real account or model.

To run the automated tests after `build.ps1`:

```powershell
powershell -ExecutionPolicy Bypass -File tests\run.ps1
```

## Licence

Highlate's own code is under the [MIT licence](LICENSE). The engine, the model and the font keep their own licences, listed below.

## Credits

Highlate uses the Bergamot engine and Mozilla's English-Italian model, the same technology behind Firefox Translations, and the Figtree font. Sources and licences are in [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt).

Highlate is an independent project. It is not affiliated with Mozilla or with any of the AI services you can connect.
