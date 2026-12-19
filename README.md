<p align="center">
  <img src="BenchAutoClicker/Assets/bench-auto-clicker-icon.png" alt="Bench Auto Clicker" width="112" height="112">
</p>

# Bench Auto Clicker

Bench Auto Clicker is a self-contained, multi-mode auto clicker for Windows 10/11. The interface follows the Windows display language (English or Russian; English fallback) and can be changed in Settings.

Version 2.1 adds a transparent mouse logo, Windows light/dark and accent-color integration, language selection, optional launch at sign-in, and a notification-area mini menu. Version 2.1.2 composes the interface as one frame and keeps mode views mounted to prevent partially painted controls during loading and switching.

Version 2.2 adds a mouse-and-repeat logo and customizable global start/stop and mode shortcuts. Settings detects duplicate, reserved, and occupied combinations before applying them.

Version 2.2.2 reduces idle display activity, preserves unfinished numeric edits during autosave, and compensates click processing time inside bursts. Concurrent shutdown requests now wait for the worker to finish.

Version 2.3 adds **macros**: record or write long keyboard-and-mouse scripts with shortcuts, typed text, smooth moves, drags, scrolling, nested loops, pixel-color and window conditions, waits with timeouts, random pauses and calls to other macros. See [Macros](#macros).

Version 2.4 adds [sharing macros](#share-and-add-macros), [built-in updates and uninstall](#updates-and-uninstall).

Version 2.5 adds a [visual step editor](#steps-view) and more accurate recording: key and mouse holds keep their real length.

Version 2.0 introduces a graphite/cyan interface, draggable numeric tracks, hold-to-repeat steppers, quick presets for every mode, physical-click and duration limits, live session metrics, and automatic settings saves. Enter `0` in a limit field to run without that limit (displayed as `∞`). A double-click counts as two clicks; an odd limit stops before the next double-click would exceed it.

## Modes

- **Speed** — steady rate from 0.2 to 50 clicks per second.
- **Random interval** — one click after a random pause. Default range is 1 to 15 seconds.
- **Burst** — several fast clicks in a row, then a configurable pause.
- **Macros** — plays a recorded or hand-written script a set number of times (0 = endless), with a speed multiplier and optional random wait variation.

In every click mode you can choose the mouse button, click at the current cursor position or a saved point, add a small random position jitter, and set a delay before start.

The UI automatically switches between wide, compact, and phone-style layouts. Each layout has a safe minimum height: the selected mode, common settings, and start button always stay visible in the window with no hidden controls or scrolling.

## Quick start

1. Run `BenchAutoClicker.exe` from the `release\windows-x64` folder.
2. Choose a mode and configure options.
3. To click at a specific spot, move the cursor there and press **F7**.
4. Press **F6** to start. Press F6 again to stop.

Open the gear button to select a language, enable **Launch at sign-in**, or enable **Tray mode**. These options are off by default except system language/theme detection. Startup opens the application only; clicking never starts automatically. Keep the executable in a permanent folder if you enable startup.

Version 2.2.1 registers a current-user Task Scheduler task that starts the app 15 seconds after sign-in, sets its working directory, and retries failed starts. Applying startup settings verifies the task and migrates the previous Run entry. Startup diagnostics are saved to `%LOCALAPPDATA%\BenchAutoClicker\startup.log`. Running `BenchAutoClicker.exe --repair-startup` repairs the registration for that executable.

In tray mode the main window is hidden from the taskbar. Click the icon near the Windows clock for quick start/stop, mode selection, session status, and **Open settings**. Double-clicking the icon also opens the main window. Closing the main window returns it to the tray; choose **Exit** in the icon's right-click menu to stop the clicker and close the application. Windows controls whether notification icons appear directly beside the clock or inside the overflow area.

Hotkeys work globally:

- **F6** — start or stop;
- **Ctrl + Shift + 1 / 2 / 3 / 4** — select Speed / Random / Burst / Macros while stopped;
- **F7** — save the current cursor position;
- **Ctrl + Shift + F6** — emergency stop.

Change the five start/mode shortcuts in **Settings → Keyboard shortcuts**: click a field and press the new combination. Escape cancels recording. Opening Settings stops the session and suspends shortcuts until the dialog closes. F7 and emergency-stop combinations remain reserved. Windows-key combinations are reserved for Windows.

If `Ctrl + Shift + F6` is already taken by another app, Bench Auto Clicker automatically tries the fallback `Ctrl + Shift + F12` and shows the active key in the sidebar. Start is blocked until an emergency stop hotkey is available.

Clicks on the Bench Auto Clicker window itself are skipped automatically. The clicker also stops when the Windows session is locked or the PC goes to sleep. It does not require administrator rights and, per Windows rules, cannot click in windows running with higher privileges.

## Macros

Select **Macros**, then **Editor…** to manage the library or **● Record** to capture a new macro. Recording starts after a 3-second countdown and stops with **F8**. While the editor is open, **F8** pressed in any window starts recording at once (F8 during the countdown skips it); F8 in the main window opens the editor and starts recording. The editor stays visible and shows the time and the number of recorded events. Shortcuts (`key Ctrl+C`), long presses (`hold W 2s`), clicks, double-clicks, drags and scrolling are folded into readable commands, with real or compact pauses. Optionally record the mouse path. Input on Bench Auto Clicker windows and injected input are not recorded.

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

Commands: `key`, `down`/`up`, `hold`, `type`, `click`/`dclick`/`rclick`/`mclick`, `mdown`/`mup`, `move`/`moverel` (optional smooth duration), `wheel`/`hwheel`, `wait` (ms, `s`, `m`, `h`, or a `min..max` range), `repeat [N] … end`, `while [not] … end`, `if [not] … else … end`, `waitpixel`, `waitwindow`, `waituntil`, `focus`, `call`, `status`, `break`, `stop`. Conditions are `pixel X Y #RRGGBB [tolerance]` and `window "title text"`. The editor's **Help** lists every command and key name, **Insert** adds templates and can capture the cursor position or the color under the cursor, and errors are shown with their line number.

**∞ Until F6** repeats the selected macro until the start/stop key is pressed again (same as repeats = 0); press it again to return to the previous count. F6 and the emergency stop work during playback. Stopping releases every held key and mouse button. Click and time limits apply to macros too. Key presses aimed at a Bench Auto Clicker window are skipped, and a macro that would press the start/stop or emergency shortcut is rejected before it starts. Macros are stored as `.bmacro` text files in `%LOCALAPPDATA%\BenchAutoClicker\Macros` .

### A key for every macro

**Keys** in Macros mode gives each macro its own global shortcut (a key, a combination, or the middle / side mouse buttons, pressed over the field; a letter or digit then does not type in other windows while the app is open) and its own repeat count (0 = until stopped). The key starts the macro at once in any window, without selecting it or waiting for the start delay. Pressing it again stops the macro, and another macro's key stops the current one and starts its own: one macro plays at a time. Start/stop and the emergency stop work as usual. Speed, pause variation and limits are shared by all macros. Renaming a macro keeps its key. A mouse button also keeps its usual action, such as Back in a browser. A macro that presses a key assigned to a macro is rejected before it starts.

Recordings often end with small mouse movements and pauses. If only those are left in the last run and you move the mouse, the macro ends at once and leaves the mouse to you. Clicks are held for 20 ms so games register them.

### Steps view

The editor shows a macro as a list of steps: an icon per command type, a plain description ("Hold W — 1.5 s", "Click right — 10, 20"), block nesting and broken lines in red. **✎ Edit** (double-click, Enter, F2) opens a form with separate fields: press the shortcut itself, take a position from the cursor, choose a mouse button; the result is checked before it is saved. **↑ / ↓** (Alt+↑/↓) move a step or a whole block, **Copy** (Ctrl+D) duplicates it, **Delete** removes it, **+ Step** inserts a command after the selected one. **</> Text** switches to the script text; both views edit the same macro.

Select several steps with Shift/Ctrl+click (Ctrl+A for all), then **Copy** (Ctrl+C), cut (Ctrl+X) and **Paste** (Ctrl+V) after the selected step, in the same or another macro; a selection that touches a block takes the whole block. The clipboard holds plain script text, so steps can also be pasted into the text view or a chat. To put one macro into the middle of another, right-click it in the library (or use **Insert → Another macro from the library**): **Insert its steps** embeds a copy you can change independently, **Insert a call** adds `call "Name"`, so later changes to that macro apply. **Copy the whole macro** puts the entire script on the clipboard.

### Recording accuracy

Input is captured on a dedicated thread using the system timestamps of each event, so a busy window no longer stretches or cuts holds. A key held for 150 ms or more becomes `hold K <time>`, a mouse button held for 250 ms or more becomes `mdown`/`wait`/`mup`, and releases keep their exact timing even with compact pauses. A recorded mouse path keeps its shape and speed (simplified to the points that matter) and plays back smoothly at the recorded pace. In games that lock the cursor to turn the camera, the real mouse motion is recorded through Raw Input and replayed as relative `moverel` motion, with clicks where the cursor is. Cursor jumps made by the game itself (for example when a chest or menu closes) are never played back as a sweep, and absolute moves are skipped while a game holds the cursor. Single `key` presses are held for 30 ms so games register them.

### Share and add macros

- **Share…** in the editor saves the selected macro, together with every macro it calls, into one `.bmacro` file on the Desktop and copies it to the clipboard, so it can be pasted straight into a chat or e-mail.
- **Add** in Macros mode (or **+ Add…** in the editor) picks a `.bmacro` or `.txt` file and adds it to your library. You can also drag files onto the window. Before adding, a preview shows the script and warns about Windows shortcuts, typed text, endless loops, a different screen size and errors. Existing macros are never overwritten: identical ones are skipped, name clashes are added as copies and their `call` lines are updated.

## Updates and uninstall

Open settings (gear button): the bottom card shows the version, **Check for updates** and **Uninstall…**.

- Updates come from the latest [GitHub release](https://github.com/TheMilize/Bench-Auto-Clicker/releases) (tag `vX.Y.Z` with a `BenchAutoClicker*.exe` asset). The file is downloaded, checked (Windows executable, product name, newer version) and replaces the running copy; the app restarts with your settings and macros intact.
- Uninstall turns off launch at sign-in, closes the app and deletes its file. Optionally it also deletes settings and macros, offering to save a copy of the macros first. Other files in the same folder are kept.

## Compatibility

| Platform | Status | Reason |
|---|---|---|
| Windows 10/11 x64 | Supported | Ready self-contained `win-x64` build |
| Linux x64 | Not supported natively | UI uses Windows Forms; input uses `user32.dll` |
| SteamOS / Steam Deck | Not supported natively | SteamOS is Linux-based; global clicks and hotkeys via Proton are not guaranteed |
| macOS Intel | Not supported | No `osx-x64` build or Core Graphics input implementation |
| macOS Apple Silicon | Not supported | No `osx-arm64` build or Core Graphics input implementation |

Test publishes for `linux-x64`, `osx-x64`, and `osx-arm64` fail because the project intentionally targets `net8.0-windows` and Windows Forms. A full port would need a cross-platform UI and separate click, global hotkey, power, and session-lock handling for each OS. Wine and Proton are not officially supported.

## Build from source

Requires .NET 8 SDK on Windows:

```powershell
dotnet build .\BenchAutoClicker\BenchAutoClicker.csproj -c Release
dotnet run --project .\BenchAutoClicker.Checks\BenchAutoClicker.Checks.csproj -c Release
dotnet run --project .\BenchAutoClicker.UiChecks\BenchAutoClicker.UiChecks.csproj -c Release -- .\TestResults\ui
dotnet run --project .\BenchAutoClicker.UiChecks\BenchAutoClicker.UiChecks.csproj -c Release -- .\TestResults\native --native-only
dotnet publish .\BenchAutoClicker\BenchAutoClicker.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o .\release\windows-x64
```

Settings are stored in `%LOCALAPPDATA%\BenchAutoClicker\settings.json`.

The logic checks use simulated input and never click on the desktop. The Windows UI checks open a diagnostic window, verify every mode at layout boundaries on connected monitors, save screenshots to `TestResults/ui`, and test session completion/restart using simulated input. They do not overwrite user preferences. Close the application before UI checks so global hotkeys are available.

## License

Distributed under the [MIT License](LICENSE).

---

# Bench Auto Clicker (RU)

Bench Auto Clicker — автономный многорежимный автокликер для Windows 10/11. Язык интерфейса определяется по Windows: русский или английский (английский — для остальных системных языков). Его можно изменить в настройках.

Версия 2.1 добавляет прозрачный знак мыши, светлую/тёмную тему и акцент Windows, выбор языка, автозапуск при входе и мини-меню возле часов. В версии 2.1.2 окно рисуется единым кадром, а разделы не пересоздаются при переключении: это устраняет поэтапное появление пустых полей.

Версия 2.2 добавляет логотип мыши со стрелкой повторения и настраиваемые глобальные сочетания для запуска/остановки и выбора режима. Настройки проверяют повторы, служебные и занятые комбинации перед применением.

Версия 2.2.2 сокращает обновления интерфейса в простое, сохраняет незаконченный ввод чисел при автосохранении и учитывает длительность обработки клика в сериях. Одновременные запросы завершения теперь ожидают полной остановки рабочего потока.

Версия 2.3 добавляет **макросы**: запись или ручное написание длинных сценариев с сочетаниями клавиш, вводом текста, плавными движениями, перетаскиванием, прокруткой, вложенными циклами, условиями по цвету пикселя и окну, ожиданиями с тайм-аутом, случайными паузами и вызовом других макросов. См. раздел [Макросы](#макросы).

Версия 2.4 добавляет [обмен макросами](#поделиться-и-добавить-макрос), [встроенное обновление и удаление](#обновление-и-удаление).

Версия 2.5 добавляет [визуальный редактор шагов](#шаги) и более точную запись: зажатия клавиш и кнопок мыши сохраняют реальную длительность.

В версии 2.0: новый графитовый интерфейс с голубым акцентом, интерактивные дорожки числовых полей, удержание `+/−`, быстрые пресеты, лимиты физических кликов и времени, статистика сессии и автоматическое сохранение настроек. `0` отключает соответствующий лимит (отображается `∞`). Двойной клик считается за два: нечётный лимит завершает сессию до следующего двойного клика, который превысил бы ограничение.

## Режимы

- **По скорости** — постоянный темп от 0,2 до 50 кликов в секунду.
- **Случайный интервал** — один клик после случайной паузы. По умолчанию диапазон составляет от 1 до 15 секунд.
- **Сериями** — несколько быстрых кликов подряд, затем настраиваемая пауза.
- **Макросы** — воспроизводит записанный или написанный сценарий заданное число раз (0 — бесконечно) с множителем скорости и случайным разбросом пауз.

Во всех режимах кликов можно выбрать кнопку мыши, кликать в текущей позиции курсора или в сохранённой точке, добавить небольшой случайный разброс позиции и настроить задержку перед запуском.

Интерфейс автоматически переключается между широким, компактным и телефонным расположением. Для каждого варианта задана безопасная минимальная высота: выбранный режим, общие настройки и кнопка запуска всегда остаются в окне одновременно, без скрытых элементов и прокрутки.

## Быстрый старт

1. Запустите `BenchAutoClicker.exe` из папки `release\windows-x64`.
2. Выберите режим и параметры.
3. Для кликов в определённом месте наведите туда курсор и нажмите **F7**.
4. Нажмите **F6** для запуска. Повторное нажатие F6 останавливает кликер.

Через кнопку-шестерёнку доступны язык, **Автозапуск при входе** и **Режим в трее**. Автозапуск и трей по умолчанию выключены; язык и тема определяются системой. Автозапуск открывает только приложение — клики автоматически не включаются. После включения автозапуска храните EXE в постоянной папке.

Версия 2.2.1 создаёт задачу Планировщика Windows для текущего пользователя с запуском через 15 секунд после входа, рабочей папкой EXE и повтором при ошибке. Применение настройки проверяет сохранённую задачу и переносит прежнюю запись Run. Журнал запуска находится в `%LOCALAPPDATA%\BenchAutoClicker\startup.log`. Команда `BenchAutoClicker.exe --repair-startup` восстанавливает регистрацию для указанного EXE.

В режиме трея главное окно скрывается с панели задач. Нажатие на значок возле часов открывает мини-меню: старт/стоп, выбор режима, состояние сессии и открытие настроек. Двойное нажатие открывает главное окно. Крестик главного окна возвращает его в трей; пункт **Выход** в меню правой кнопки останавливает кликер и завершает приложение. Расположением значка возле часов или в скрытой области управляет Windows.

Горячие клавиши работают глобально:

- **F6** — запуск или остановка;
- **Ctrl + Shift + 1 / 2 / 3 / 4** — выбор «Скорость» / «Случайно» / «Серии» / «Макросы» при остановленном кликере;
- **F7** — сохранить текущую позицию курсора;
- **Ctrl + Shift + F6** — аварийная остановка.

Все пять сочетаний запуска и режимов меняются через **Настройки → Горячие клавиши**: нажмите поле и новое сочетание. Escape отменяет запись. Открытие настроек останавливает сессию и отключает горячие клавиши до закрытия диалога. F7 и аварийные сочетания остаются служебными. Сочетания с клавишей Windows зарезервированы системой.

Если `Ctrl + Shift + F6` уже занята другой программой, Bench Auto Clicker автоматически попробует резервную комбинацию `Ctrl + Shift + F12` и покажет фактическую клавишу в боковой панели. Без доступной аварийной комбинации запуск блокируется.

Клики по самому окну Bench Auto Clicker автоматически пропускаются. Кликер также останавливается при блокировке сеанса Windows и переходе компьютера в сон. Он не запрашивает права администратора и по правилам Windows не сможет кликать в окнах, запущенных с более высокими правами.

## Макросы

Выберите режим **Макросы**, затем **Редактор…** для работы с библиотекой или **● Запись** для новой записи. Запись начинается через 3 секунды и останавливается клавишей **F8**. Пока открыт редактор, **F8** в любом окне сразу начинает запись (F8 во время отсчёта пропускает его); F8 в главном окне открывает редактор и начинает запись. Редактор не сворачивается и показывает время и число записанных событий. Сочетания (`key Ctrl+C`), долгие нажатия (`hold W 2s`), клики, двойные клики, перетаскивания и прокрутка превращаются в читаемые команды с реальными или короткими паузами. Траекторию мыши можно записывать по желанию. Ввод в окнах Bench Auto Clicker и программный ввод не записываются.

Команды: `key`, `down`/`up`, `hold`, `type`, `click`/`dclick`/`rclick`/`mclick`, `mdown`/`mup`, `move`/`moverel` (с необязательной длительностью плавного движения), `wheel`/`hwheel`, `wait` (мс, `s`, `m`, `h` или диапазон `min..max`), `repeat [N] … end`, `while [not] … end`, `if [not] … else … end`, `waitpixel`, `waitwindow`, `waituntil`, `focus`, `call`, `status`, `break`, `stop`. Условия: `pixel X Y #RRGGBB [допуск]` и `window "часть заголовка"`. Кнопка **Справка** в редакторе содержит все команды и названия клавиш, **Вставить** добавляет шаблоны и умеет захватывать позицию курсора и цвет под ним, ошибки показываются с номером строки.

**∞ До F6** повторяет выбранный макрос, пока снова не нажата клавиша запуска/остановки (то же, что «Повторов = 0»); повторное нажатие возвращает прежнее число. F6 и аварийная остановка работают во время воспроизведения. Остановка отпускает все зажатые клавиши и кнопки мыши. Лимиты кликов и времени действуют и для макросов. Нажатия, направленные в окно Bench Auto Clicker, пропускаются, а макрос, который нажимал бы сочетание запуска/остановки или аварийной остановки, отклоняется до старта. Макросы хранятся как текстовые файлы `.bmacro` в `%LOCALAPPDATA%\BenchAutoClicker\Macros`, .

### Своя клавиша для каждого макроса

Кнопка **Клавиши** в режиме «Макросы» назначает каждому макросу своё глобальное сочетание (клавиша, сочетание, средняя или боковая кнопка мыши — её нажимают над полем; буква или цифра при этом не печатается в других окнах, пока программа открыта) и своё число повторов (0 — пока не остановите). Клавиша сразу запускает макрос в любом окне: выбирать его и ждать задержку перед стартом не нужно. Повторное нажатие останавливает макрос, а клавиша другого макроса останавливает текущий и запускает свой: одновременно играет один макрос. Запуск/стоп и аварийная остановка работают как обычно. Скорость, разброс пауз и лимиты общие для всех макросов. При переименовании макроса клавиша сохраняется. Кнопка мыши сохраняет и обычное действие, например «Назад» в браузере. Макрос, который сам нажимает назначенную макросу клавишу, отклоняется до старта.

Записи часто заканчиваются мелкими движениями мыши и паузами. Если в последнем повторе остались только они и вы двинули мышью, макрос сразу завершается и отдаёт мышь вам. Клик удерживается 20 мс, чтобы его замечали игры.

### Шаги

Редактор показывает макрос списком шагов: значок по типу команды, понятное описание («Удерживать W — 1,5 с», «Клик правой — 10, 20»), вложенность блоков и ошибочные строки красным. **✎ Изменить** (двойной щелчок, Enter, F2) открывает форму с отдельными полями: можно просто нажать нужное сочетание, взять координаты с курсора, выбрать кнопку мыши; результат проверяется до сохранения. **↑ / ↓** (Alt+↑/↓) перемещают шаг или весь блок, **Копия** (Ctrl+D) дублирует, **Удалить** удаляет, **+ Шаг** вставляет команду после выбранной. **</> Текст** переключает на текст сценария; оба вида редактируют один и тот же макрос.

Несколько шагов выделяются Shift/Ctrl+щелчком (Ctrl+A — все); затем **Копировать** (Ctrl+C), вырезать (Ctrl+X) и **Вставить** (Ctrl+V) после выбранного шага — в том же или другом макросе; если выделение задевает блок, он берётся целиком. В буфер попадает обычный текст сценария, поэтому шаги можно вставить и в текстовый вид, и в чат. Чтобы вставить один макрос в середину другого, щёлкните его правой кнопкой в библиотеке (или **Вставить → Другой макрос из библиотеки**): **Вставить его шаги** встраивает копию, которую можно менять отдельно, **Вставить вызов** добавляет `call "Имя"` — тогда последующие изменения того макроса будут учитываться. **Копировать весь макрос** кладёт весь сценарий в буфер обмена.

### Точность записи

Ввод перехватывается в отдельном потоке с системным временем каждого события, поэтому занятое окно больше не растягивает и не обрезает зажатия. Клавиша, зажатая на 150 мс и дольше, записывается как `hold K <время>`, кнопка мыши от 250 мс — как `mdown`/`wait`/`mup`, а отпускания сохраняют точное время даже с короткими паузами. Записанная траектория мыши сохраняет форму и скорость (упрощается до значимых точек) и воспроизводится плавно в записанном темпе. В играх, где курсор зафиксирован и мышь вращает камеру, записывается реальное движение мыши (Raw Input) и воспроизводится как относительное `moverel`, а клики — там, где курсор. Скачки курсора, которые делает сама игра (например, при закрытии сундука или меню), не превращаются в движение, а абсолютные перемещения пропускаются, пока игра держит курсор. Одиночное нажатие `key` удерживается 30 мс, чтобы его замечали игры.

### Поделиться и добавить макрос

- **Поделиться…** в редакторе сохраняет выбранный макрос вместе со всеми вызываемыми им макросами в один файл `.bmacro` на рабочем столе и копирует его в буфер обмена — его можно сразу вставить в чат или письмо.
- **Добавить** в режиме «Макросы» (или **+ Добавить…** в редакторе) выбирает файл `.bmacro` или `.txt` и добавляет его в вашу библиотеку. Файлы можно и просто перетащить на окно. Перед добавлением показывается текст макроса и предупреждения: Windows-сочетания, ввод текста, бесконечные циклы, другое разрешение экрана, ошибки. Ваши макросы никогда не перезаписываются: одинаковые пропускаются, совпадающие по имени добавляются копией, а строки `call` исправляются.

## Обновление и удаление

Откройте настройки (шестерёнка): в нижней карточке — версия, **Проверить обновления** и **Удалить с ПК…**.

- Обновления берутся из последнего [релиза на GitHub](https://github.com/TheMilize/Bench-Auto-Clicker/releases) (тег `vX.Y.Z` с файлом `BenchAutoClicker*.exe`). Файл скачивается, проверяется (исполняемый файл Windows, название продукта, более новая версия) и заменяет текущую копию; приложение перезапускается, настройки и макросы сохраняются.
- Удаление отключает автозапуск, закрывает приложение и удаляет его файл. По желанию удаляются и настройки с макросами — перед этим можно сохранить копию макросов. Другие файлы в той же папке не трогаются.

## Совместимость

| Платформа | Статус | Причина |
|---|---|---|
| Windows 10/11 x64 | Поддерживается | Готовая автономная сборка `win-x64` |
| Linux x64 | Не поддерживается нативно | Интерфейс использует Windows Forms, а ввод — `user32.dll` |
| SteamOS / Steam Deck | Не поддерживается нативно | SteamOS основана на Linux; работа глобальных кликов и хоткеев через Proton не гарантируется |
| macOS Intel | Не поддерживается | Нет сборки `osx-x64` и реализации ввода через Core Graphics |
| macOS Apple Silicon | Не поддерживается | Нет сборки `osx-arm64` и реализации ввода через Core Graphics |

Проверочные публикации для `linux-x64`, `osx-x64` и `osx-arm64` завершаются ошибкой, поскольку проект целенаправленно использует `net8.0-windows` и Windows Forms. Для полноценного переноса понадобится кроссплатформенный интерфейс и отдельные реализации кликов, глобальных горячих клавиш, управления питанием и блокировкой сеанса для каждой ОС. Wine и Proton официально не поддерживаются.

## Сборка из исходников

Требуется .NET 8 SDK на Windows:

```powershell
dotnet build .\BenchAutoClicker\BenchAutoClicker.csproj -c Release
dotnet run --project .\BenchAutoClicker.Checks\BenchAutoClicker.Checks.csproj -c Release
dotnet publish .\BenchAutoClicker\BenchAutoClicker.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o .\release\windows-x64
```

Настройки сохраняются в `%LOCALAPPDATA%\BenchAutoClicker\settings.json`.

## Лицензия

Проект распространяется по [лицензии MIT](LICENSE).
