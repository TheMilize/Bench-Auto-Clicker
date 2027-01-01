<p align="center">
  <picture>
    <source media="(prefers-color-scheme: light)" srcset="BenchAutoClicker/Assets/bench-auto-clicker-icon-on-light.svg">
    <img src="BenchAutoClicker/Assets/bench-auto-clicker-icon.png" alt="Bench Auto Clicker" width="112" height="112">
  </picture>
</p>

# Bench Auto Clicker

**English** · [Русский](#bench-auto-clicker-ru)

An auto clicker with macros for Windows 10/11 x64. One file: nothing to install, no administrator rights needed. The interface is in English and Russian.

**[Download the latest version](https://github.com/TheMilize/Bench-Auto-Clicker/releases/latest)** · [All versions and changes](https://github.com/TheMilize/Bench-Auto-Clicker/releases)

<p align="center">
  <img src="docs/images/main-en.png" alt="Main window in Speed mode" width="640">
</p>

## Modes

- **Speed** — a steady rate from 0.2 to 50 clicks per second.
- **Random** — one click after a random pause, from 1 to 15 seconds by default.
- **Burst** — several fast clicks in a row, then a pause.
- **Macros** — plays a recorded or written script: keys, text, clicks, mouse movement.

For clicks you choose the mouse button, the place (the cursor or a saved point), a small random offset, the delay before the start, and limits by clicks and time (`0` means no limit; a double-click counts as two).

## Quick start

1. Run `BenchAutoClicker.exe` and choose a mode.
2. To click at one spot, point at it and press **F7**.
3. Press **F6** to start and **F6** again to stop.

| Key (in any window) | Action |
|---|---|
| **F6** | start or stop |
| **F7** | save the cursor position for clicks |
| **Ctrl + Shift + 1 / 2 / 3 / 4** | Speed / Random / Burst / Macros, while stopped |
| **Ctrl + Shift + F6** | emergency stop |

The start and mode keys can be changed in the settings (gear button).

<details>
<summary>More about shortcuts and stopping</summary>

- To change a shortcut, click its field in **Settings → Keyboard shortcuts** and press the new combination; Esc cancels. Opening the settings stops the session and turns the shortcuts off until the window is closed.
- F7, the emergency stop and combinations with the Windows key are reserved.
- If another program has taken `Ctrl + Shift + F6`, the emergency stop moves to `Ctrl + Shift + F12`; the sidebar shows the active key. Without an emergency key the clicker does not start.
- Clicks on the Bench Auto Clicker window itself are skipped. The clicker stops when Windows is locked or the PC goes to sleep.
- Windows does not let it click in programs that run with higher rights.

</details>

<details>
<summary>Tray icon and launch at login</summary>

Both options are in the settings and are off by default.

**Menu next to the clock**

- The main window leaves the taskbar. A click on the tray icon opens a small window with start/stop, the mode and the session status. In Macros mode it also lists the macros: click a name to start one, use the switch to turn it off or on.
- The right-click menu does the same from any mode: **Run a macro** and **Enabled macros**. A macro started from the tray uses the delay, repeats and speed set in the main window.
- A double-click opens the main window, and closing that window returns it to the tray. **Exit** in the right-click menu closes the app. Windows may keep the icon behind the **^** arrow.

**Launch at login**

- It only opens the app: clicking never starts by itself. Keep the exe in a permanent folder.
- It is a Task Scheduler task of the current user that starts the app 15 seconds after sign-in and tries again if that fails. The log is `%LOCALAPPDATA%\BenchAutoClicker\startup.log`; `BenchAutoClicker.exe --repair-startup` registers the task again.

</details>

## Macros

Choose **Macros** and press **● Record**: in 3 seconds the app starts recording your keys, clicks and scrolling, and **F8** stops it. Save the macro, close the editor and press **F6** to play it.

<p align="center">
  <img src="docs/images/editor-en.png" alt="Macro editor with a list of steps" width="640">
</p>

- **Editor** — a macro is a list of steps that you can change, move and copy; **Ctrl+Z** undoes any change. It can also be written as text, with loops, conditions and calls to other macros.
- **Keys** — every macro can have its own key or mouse button and its own number of repeats.
- **Turning off** — **Settings → Macros** switches off the macros you do not need now. They are not deleted.
- **Sharing** — **Share…** in the editor saves a macro to one file, **Add** shows what is inside such a file before adding it.

<details>
<summary>Script example and commands</summary>

```text
key Win+R
wait 600
type "notepad"
key Enter
waitwindow "Notepad" timeout 10s
repeat 3
    type "Hello!\n" 15
    wait 200..400
end
if pixel 100 200 #FF0000 15
    click right 100 200
else
    call "Other macro"
end
```

| | Commands |
|---|---|
| Keyboard | `key`, `down` / `up`, `hold`, `type` |
| Mouse | `click`, `dclick`, `rclick`, `mclick`, `mdown` / `mup`, `move`, `moverel`, `wheel`, `hwheel` |
| Waiting | `wait` (ms, `s`, `m`, `h` or a range `200..400`), `waitpixel`, `waitwindow`, `waituntil` |
| Loops and conditions | `repeat [N]`, `while [not]`, `if [not]` … `else`, each closed with `end`; `break`, `stop` |
| Other | `focus`, `call`, `status` |

Conditions are `pixel X Y #RRGGBB [tolerance]` and `window "part of the title"`. **Help** in the editor explains every command and key name. **Insert** adds templates and can take the cursor position or the color under the cursor.

</details>

<details>
<summary>Editor: steps, copying, undo</summary>

- Double-click a step (or press Enter, F2, **✎ Edit**) to change it in a form: press the shortcut itself, take the position from the cursor, choose a mouse button. Steps with errors are red.
- **Alt+↑ / ↓** move a step or a whole block, **Ctrl+D** duplicates it, **Delete** removes it, **+ Step** adds a command after the selected one.
- Select several steps with Shift or Ctrl + click. **Ctrl+C**, **Ctrl+X** and **Ctrl+V** work within a macro and between macros. The clipboard holds plain text, so steps can also be sent in a chat.
- **Ctrl+Z** undoes any change, deleted steps included; **Ctrl+Y** repeats it. Every macro has its own history until the editor is closed.
- **Insert → Another macro from the library** adds a copy of its steps or a call, `call "Name"`, which follows later changes to that macro. Renaming a macro corrects its calls in the other macros.
- **</> Text** shows the same macro as a script.

</details>

<details>
<summary>Keys, repeats and turning off</summary>

- A macro's key starts it at once in any window, without selecting it or waiting for the delay. Pressing the key again stops the macro, and the key of another macro switches to that one: one macro plays at a time.
- It can be a key, a combination, or the middle or a side mouse button (press it over the field). While the app is open, an assigned letter or digit does not type in other windows; a mouse button keeps its usual action.
- `0` repeats means until you stop it. **∞ Until F6** does the same for the macro selected in the main window. Speed, wait variation and limits are shared by all macros.
- A macro that presses the start key, the emergency key or a key assigned to a macro does not start.
- A macro that is off leaves the list in the main window and frees its key for other programs. It stays in the editor, marked **off**, and other macros can still `call` it. Two macros may share a key while one of them is off, so you can keep a set for each game.

</details>

<details>
<summary>How recording and playback work</summary>

- While the editor is open, **F8** in any window starts recording at once, without the countdown.
- Shortcuts, long presses, double-clicks, drags and scrolling become readable commands. Keys held for 150 ms or longer and mouse buttons held for 250 ms or longer keep their real length.
- **Mouse path** also records how the mouse moves. **Timing** keeps the real pauses; without it they are 50 ms.
- In games that lock the cursor to turn the camera, the real mouse motion is recorded and played back as relative motion. Cursor jumps made by the game are not played back.
- Key presses last 30 ms and clicks 20 ms, so that games notice them.
- If only mouse movement and pauses are left at the end and you move the mouse, the macro ends at once.
- Stopping releases all held keys and buttons. Click and time limits apply to macros too.
- Input in the app's own windows is neither recorded nor played back.

</details>

<details>
<summary>Sharing and adding</summary>

- **Share…** saves the macro, together with every macro it calls, to one `.bmacro` file and copies it to the clipboard, so it can be pasted straight into a chat.
- **Add** takes `.bmacro` and `.txt` files; you can also drag them onto the window. Before adding, you see the script and warnings about Windows shortcuts, typed text, endless loops, another screen size and errors.
- Your macros are never overwritten: identical ones are skipped, and a macro with a taken name is added as a copy.

</details>

## Updates and uninstall

Both are at the bottom of the settings.

- **Check for updates** installs the latest version from the releases page and restarts the app. The file is installed only if its SHA-256 checksum matches the one published by GitHub.
- **Uninstall…** removes the app and, if you choose so, your settings and macros; it offers to save a copy of the macros first. Other files in the folder are kept.

Settings and macros are stored in `%LOCALAPPDATA%\BenchAutoClicker`.

## Compatibility

Windows 10/11 x64 only. Linux, SteamOS (Steam Deck) and macOS are not supported, because the app is built on Windows Forms and `user32.dll`; Wine and Proton are not officially supported either.

## Build from source

Requires .NET 8 SDK on Windows:

```powershell
dotnet publish .\BenchAutoClicker\BenchAutoClicker.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o .\release\windows-x64
```

<details>
<summary>Running the checks</summary>

```powershell
dotnet run --project .\BenchAutoClicker.Checks\BenchAutoClicker.Checks.csproj -c Release
dotnet run --project .\BenchAutoClicker.UiChecks\BenchAutoClicker.UiChecks.csproj -c Release -- .\TestResults\ui
dotnet run --project .\BenchAutoClicker.UiChecks\BenchAutoClicker.UiChecks.csproj -c Release -- .\TestResults\native --native-only
```

The first command checks the logic with simulated input and never clicks on the desktop. The other two open test windows and save screenshots to `TestResults`; they do not overwrite your settings. Close the app first, so that its shortcuts are free.

</details>

## License

[MIT](LICENSE)

---

# Bench Auto Clicker (RU)

[English](#bench-auto-clicker) · **Русский**

Автокликер с макросами для Windows 10/11 x64. Один файл: устанавливать ничего не нужно, права администратора не требуются. Интерфейс на русском и английском.

**[Скачать последнюю версию](https://github.com/TheMilize/Bench-Auto-Clicker/releases/latest)** · [Все версии и изменения](https://github.com/TheMilize/Bench-Auto-Clicker/releases)

<p align="center">
  <img src="docs/images/main-ru.png" alt="Главное окно в режиме «Скорость»" width="640">
</p>

## Режимы

- **Скорость** — постоянный темп от 0,2 до 50 кликов в секунду.
- **Случайно** — один клик после случайной паузы, по умолчанию от 1 до 15 секунд.
- **Серии** — несколько быстрых кликов подряд, затем пауза.
- **Макросы** — выполняет записанный или написанный сценарий: клавиши, текст, клики, движения мыши.

Для кликов выбираются кнопка мыши, место (за курсором или в сохранённой точке), небольшой случайный разброс, задержка перед стартом, лимиты кликов и времени (`0` — без лимита, двойной клик считается за два).

## Быстрый старт

1. Запустите `BenchAutoClicker.exe` и выберите режим.
2. Чтобы кликать в одном месте, наведите туда курсор и нажмите **F7**.
3. Нажмите **F6** для запуска и ещё раз **F6** для остановки.

| Клавиша (в любом окне) | Действие |
|---|---|
| **F6** | запуск или остановка |
| **F7** | запомнить место курсора для кликов |
| **Ctrl + Shift + 1 / 2 / 3 / 4** | «Скорость» / «Случайно» / «Серии» / «Макросы», пока кликер остановлен |
| **Ctrl + Shift + F6** | аварийная остановка |

Клавиши запуска и режимов меняются в настройках (кнопка-шестерёнка).

<details>
<summary>Подробнее о клавишах и остановке</summary>

- Чтобы сменить сочетание, нажмите на его поле в **Настройки → Горячие клавиши** и нажмите новое; Esc отменяет. При открытии настроек сессия останавливается, а горячие клавиши не работают, пока окно не закрыто.
- F7, аварийная остановка и сочетания с клавишей Windows зарезервированы.
- Если `Ctrl + Shift + F6` занято другой программой, аварийной остановкой становится `Ctrl + Shift + F12`; действующая клавиша показана в боковой панели. Без аварийной клавиши кликер не запускается.
- Клики по самому окну Bench Auto Clicker пропускаются. Кликер останавливается при блокировке Windows и переходе компьютера в сон.
- В программах, запущенных с более высокими правами, Windows кликать не даёт.

</details>

<details>
<summary>Значок в трее и автозапуск</summary>

Обе возможности включаются в настройках, по умолчанию они выключены.

**Меню возле часов**

- Главное окно скрывается с панели задач. Щелчок по значку в трее открывает небольшое окно: старт/стоп, режим и состояние сессии. В режиме «Макросы» там виден и список макросов: щелчок по имени запускает макрос, переключатель отключает или включает его.
- Меню правой кнопки делает то же из любого режима: **Запустить макрос** и **Включённые макросы**. Запуск из трея использует задержку, повторы и скорость из главного окна.
- Двойной щелчок открывает главное окно, а его закрытие возвращает программу в трей. **Выход** в меню правой кнопки закрывает программу. Windows может прятать значок за стрелкой **^**.

**Автозапуск**

- Открывает только программу: клики сами не начинаются. Храните exe в постоянной папке.
- Это задача Планировщика Windows для текущего пользователя: она запускает программу через 15 секунд после входа и повторяет попытку при ошибке. Журнал — `%LOCALAPPDATA%\BenchAutoClicker\startup.log`, заново создать задачу можно командой `BenchAutoClicker.exe --repair-startup`.

</details>

## Макросы

Выберите режим **Макросы** и нажмите **● Запись**: через 3 секунды программа начнёт записывать клавиши, клики и прокрутку, **F8** остановит запись. Сохраните макрос, закройте редактор и нажмите **F6**, чтобы его выполнить.

<p align="center">
  <img src="docs/images/editor-ru.png" alt="Редактор макросов со списком шагов" width="640">
</p>

- **Редактор** — макрос показан списком шагов: их можно менять, переставлять и копировать, **Ctrl+Z** отменяет любую правку. Макрос можно писать и текстом: с циклами, условиями и вызовом других макросов.
- **Клавиши** — у каждого макроса может быть своя клавиша или кнопка мыши и своё число повторов.
- **Отключение** — в **Настройки → Макросы** можно отключить то, что сейчас не нужно. Макрос при этом не удаляется.
- **Обмен** — **Поделиться…** в редакторе сохраняет макрос в один файл, **Добавить** показывает, что внутри такого файла, и только потом добавляет его.

<details>
<summary>Пример сценария и команды</summary>

```text
key Win+R
wait 600
type "notepad"
key Enter
waitwindow "Блокнот" timeout 10s
repeat 3
    type "Привет!\n" 15
    wait 200..400
end
if pixel 100 200 #FF0000 15
    click right 100 200
else
    call "Другой макрос"
end
```

| | Команды |
|---|---|
| Клавиатура | `key`, `down` / `up`, `hold`, `type` |
| Мышь | `click`, `dclick`, `rclick`, `mclick`, `mdown` / `mup`, `move`, `moverel`, `wheel`, `hwheel` |
| Ожидание | `wait` (мс, `s`, `m`, `h` или диапазон `200..400`), `waitpixel`, `waitwindow`, `waituntil` |
| Циклы и условия | `repeat [N]`, `while [not]`, `if [not]` … `else`, каждый блок закрывает `end`; `break`, `stop` |
| Прочее | `focus`, `call`, `status` |

Условия: `pixel X Y #RRGGBB [допуск]` и `window "часть заголовка"`. **Справка** в редакторе объясняет все команды и названия клавиш. **Вставить** добавляет шаблоны и умеет брать позицию курсора или цвет под ним.

</details>

<details>
<summary>Редактор: шаги, копирование, отмена</summary>

- Двойной щелчок по шагу (или Enter, F2, **✎ Изменить**) открывает форму: можно нажать само сочетание, взять место с курсора, выбрать кнопку мыши. Шаги с ошибками показаны красным.
- **Alt+↑ / ↓** перемещают шаг или весь блок, **Ctrl+D** дублирует, **Delete** удаляет, **+ Шаг** добавляет команду после выбранной.
- Несколько шагов выделяются щелчком с Shift или Ctrl. **Ctrl+C**, **Ctrl+X** и **Ctrl+V** работают внутри макроса и между макросами. В буфер попадает обычный текст, поэтому шаги можно отправить и в чат.
- **Ctrl+Z** отменяет любую правку, в том числе удаление шагов, **Ctrl+Y** возвращает её. У каждого макроса своя история, она хранится до закрытия редактора.
- **Вставить → Другой макрос из библиотеки** добавляет копию его шагов или вызов `call "Имя"`, который учитывает будущие изменения того макроса. При переименовании макроса его вызовы в других макросах исправляются сами.
- **</> Текст** показывает тот же макрос текстом.

</details>

<details>
<summary>Клавиши, повторы и отключение</summary>

- Клавиша макроса запускает его сразу и в любом окне: выбирать макрос и ждать задержку не нужно. Повторное нажатие останавливает макрос, а клавиша другого макроса переключает на него: одновременно играет один.
- Подходит клавиша, сочетание, средняя или боковая кнопка мыши (её нажимают над полем). Пока программа открыта, назначенная буква или цифра не печатается в других окнах, а кнопка мыши сохраняет обычное действие.
- `0` повторов — пока не остановите. **∞ До F6** делает то же для макроса, выбранного в главном окне. Скорость, разброс пауз и лимиты общие для всех макросов.
- Макрос, который сам нажимает клавишу запуска, аварийную клавишу или клавишу, назначенную макросу, не запускается.
- Отключённый макрос пропадает из списка в главном окне и освобождает клавишу для других программ. В редакторе он остаётся с пометкой **откл.**, и другие макросы по-прежнему могут вызвать его через `call`. Двум макросам можно дать одну клавишу, пока один из них отключён, — удобно держать набор для каждой игры.

</details>

<details>
<summary>Как работают запись и выполнение</summary>

- Пока открыт редактор, **F8** в любом окне начинает запись сразу, без отсчёта.
- Сочетания, долгие нажатия, двойные клики, перетаскивания и прокрутка превращаются в понятные команды. Зажатия клавиш от 150 мс и кнопок мыши от 250 мс сохраняют настоящую длительность.
- **Траектория** записывает и движения мыши. **Паузы** сохраняют настоящие паузы; без этого они по 50 мс.
- В играх, где курсор зафиксирован и мышь вращает камеру, записывается настоящее движение мыши и воспроизводится как относительное. Скачки курсора, которые делает сама игра, не воспроизводятся.
- Нажатие клавиши длится 30 мс, клик — 20 мс, чтобы их замечали игры.
- Если в конце остались только движения мыши и паузы, а вы двинули мышью, макрос сразу завершается.
- При остановке отпускаются все зажатые клавиши и кнопки. Лимиты кликов и времени действуют и для макросов.
- Ввод в окнах самой программы не записывается и не воспроизводится.

</details>

<details>
<summary>Как поделиться макросом и добавить чужой</summary>

- **Поделиться…** сохраняет макрос вместе со всеми макросами, которые он вызывает, в один файл `.bmacro` и копирует его в буфер обмена: файл можно сразу вставить в чат.
- **Добавить** принимает файлы `.bmacro` и `.txt`; их можно и перетащить на окно. Перед добавлением видны текст макроса и предупреждения: сочетания Windows, ввод текста, бесконечные циклы, другое разрешение экрана, ошибки.
- Ваши макросы не перезаписываются: одинаковые пропускаются, а макрос с занятым именем добавляется копией.

</details>

## Обновление и удаление

Обе кнопки находятся внизу настроек.

- **Проверить обновления** устанавливает последнюю версию со страницы релизов и перезапускает программу. Файл устанавливается, только если его контрольная сумма SHA-256 совпала с опубликованной на GitHub.
- **Удалить с ПК…** удаляет программу и, по желанию, настройки с макросами; перед этим можно сохранить копию макросов. Другие файлы в папке остаются.

Настройки и макросы хранятся в `%LOCALAPPDATA%\BenchAutoClicker`.

## Совместимость

Только Windows 10/11 x64. Linux, SteamOS (Steam Deck) и macOS не поддерживаются: программа построена на Windows Forms и `user32.dll`. Wine и Proton официально тоже не поддерживаются.

## Сборка из исходников

Нужен .NET 8 SDK на Windows:

```powershell
dotnet publish .\BenchAutoClicker\BenchAutoClicker.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o .\release\windows-x64
```

<details>
<summary>Запуск проверок</summary>

```powershell
dotnet run --project .\BenchAutoClicker.Checks\BenchAutoClicker.Checks.csproj -c Release
dotnet run --project .\BenchAutoClicker.UiChecks\BenchAutoClicker.UiChecks.csproj -c Release -- .\TestResults\ui
dotnet run --project .\BenchAutoClicker.UiChecks\BenchAutoClicker.UiChecks.csproj -c Release -- .\TestResults\native --native-only
```

Первая команда проверяет логику на имитации ввода и никогда не кликает по рабочему столу. Две другие открывают тестовые окна и сохраняют снимки в `TestResults`; ваши настройки они не перезаписывают. Перед запуском закройте программу, чтобы её сочетания были свободны.

</details>

## Лицензия

[MIT](LICENSE)
