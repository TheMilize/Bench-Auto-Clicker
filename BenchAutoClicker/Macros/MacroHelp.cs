namespace BenchAutoClicker;

internal static class MacroHelp
{
    public static string Text => MacroText.T(Russian, English);

    private const string Russian = """
        МАКРОСЫ BENCH AUTO CLICKER
        Одна команда на строку. # в начале строки или // — комментарий.
        Регистр не важен. Отступы — только для удобства чтения.

        КЛАВИАТУРА
          key Ctrl+Shift+S          нажать сочетание
          key Tab x5                нажать 5 раз
          down Shift / up Shift     зажать / отпустить
          hold W 2s                 держать клавишу 2 секунды
          type "Привет\n"           напечатать текст (\n — Enter, \t — Tab)
          type "текст" 40           печатать с паузой 40 мс между символами
          Клавиши: A–Z, 0–9, F1–F24, Enter, Esc, Tab, Space, Backspace,
          Delete, Insert, Home, End, PageUp, PageDown, Left/Right/Up/Down,
          Ctrl, Shift, Alt, Win, RCtrl, RShift, RAlt, CapsLock, NumLock,
          Num0–Num9, NumAdd, NumSubtract, NumMultiply, NumDivide, NumDecimal,
          Minus, Equals, Comma, Period, Slash, Semicolon, Quote, LBracket,
          RBracket, Backslash, Tilde, PrintScreen, Pause, Apps, VolumeUp,
          VolumeDown, VolumeMute, MediaPlay, MediaNext, MediaPrev, MediaStop,
          а также любой код: vk0x41.

        МЫШЬ
          click                     левый клик в текущей точке
          click right 640 360       правый клик в точке X Y
          click 640 360 x3          три клика
          dclick 640 360            двойной клик
          rclick / mclick           правый / средний клик
          mdown left 100 100        зажать кнопку (left, right, middle, x1, x2)
          mup left 300 100          отпустить кнопку
          move 800 400              переместить курсор мгновенно
          move 800 400 300          плавно за 300 мс
          moverel 50 -20            сместить относительно текущей позиции
          wheel 3 / wheel -3        прокрутка вверх / вниз (деления)
          hwheel 2                  горизонтальная прокрутка

        ПАУЗЫ (по умолчанию миллисекунды; суффиксы ms, s, m, h)
          wait 500                  пауза 500 мс
          wait 1.5s                 пауза 1,5 с
          wait 300..900             случайная пауза от 300 до 900 мс

        ЦИКЛЫ И УСЛОВИЯ (каждый блок закрывается end)
          repeat 10 … end           повторить 10 раз
          repeat … end              бесконечно (до F6, лимита или stop)
          while window "Блокнот" … end
          while not pixel 10 20 #FFFFFF … end
          if pixel 100 200 #FF0000 15 … else … end
          if window "Chrome" … end
          break                     выйти из текущего цикла
          stop                      завершить макрос

          Условия:
            pixel X Y #RRGGBB [допуск 0–255, по умолчанию 10]
            window "часть заголовка активного окна"
            not перед условием — отрицание

        ОЖИДАНИЕ И ОКНА
          waitpixel 100 200 #00FF00 10 timeout 30s
          waitwindow "Блокнот" timeout 10s
          waituntil not pixel 5 5 #000000
          focus "Блокнот"           активировать окно по части заголовка
          Без timeout ожидание бесконечно. При истечении макрос останавливается.

        ПРОЧЕЕ
          call "Другой макрос"      выполнить другой макрос из библиотеки
          status "Этап 2"           показать текст в строке состояния

        ЗАПУСК
          Выберите режим «Макросы», макрос, число повторов (0 — бесконечно),
          скорость (200% — вдвое быстрее) и разброс пауз (имитация человека).
          F6 — запуск/стоп, Ctrl+Shift+F6 — аварийная остановка.
          Кнопка «Клавиши» — своя клавиша и число повторов для каждого макроса:
          запускает его в любом окне, повторное нажатие останавливает,
          клавиша другого макроса переключает на него.
          Ненужный сейчас макрос отключается там же или в настройках:
          он не запускается и освобождает клавишу, но остаётся
          в библиотеке, и call по-прежнему его выполняет.
          Запускать и отключать макросы можно и из значка в трее.
          Если до конца остались только движения мыши и паузы, а вы двинули
          мышью, макрос сразу завершается.
          Лимиты кликов и времени из «Настроек сессии» тоже действуют.
          При остановке все зажатые клавиши и кнопки отпускаются.
          Ввод в окна Bench Auto Clicker блокируется.

        ОТМЕНА И ИМЕНА
          Ctrl+Z отменяет любую правку, в том числе удаление шагов,
          Ctrl+Y возвращает её. История хранится до закрытия редактора.
          При переименовании макроса call в других макросах исправляется сам.

        КОПИРОВАНИЕ И ВСТАВКА
          В «Шагах» выделите шаги (Shift/Ctrl+щелчок, Ctrl+A — все),
          Ctrl+C — копировать, Ctrl+X — вырезать, Ctrl+V — вставить после
          выбранного шага, в том же или другом макросе. Блок копируется целиком.
          Правый щелчок по макросу в библиотеке: «Копировать весь макрос»,
          «Вставить его шаги» (копия) или «Вставить вызов» (call — потом
          изменения в том макросе будут учитываться). То же — в «Вставить» →
          «Другой макрос из библиотеки».

        ЗАПИСЬ
          «Записать» → 3 секунды на переключение → выполните действия → F8.
          Или, пока открыт редактор, нажмите F8 прямо в нужном окне —
          запись начнётся сразу. Повторное F8 останавливает запись.
          Сочетания, удержания, клики, двойные клики, перетаскивания
          и прокрутка превращаются в команды. Запись вставляется под курсор.
          В редакторе: «Вставить» → «Ждать цвет под курсором» добавляет
          проверку пикселя с реальным цветом экрана.
        """;

    private const string English = """
        BENCH AUTO CLICKER MACROS
        One command per line. A leading # or // starts a comment.
        Commands are case-insensitive. Indentation is only for readability.

        KEYBOARD
          key Ctrl+Shift+S          press a shortcut
          key Tab x5                press 5 times
          down Shift / up Shift     hold / release
          hold W 2s                 hold a key for 2 seconds
          type "Hello\n"            type text (\n = Enter, \t = Tab)
          type "text" 40            type with 40 ms between characters
          Keys: A–Z, 0–9, F1–F24, Enter, Esc, Tab, Space, Backspace,
          Delete, Insert, Home, End, PageUp, PageDown, Left/Right/Up/Down,
          Ctrl, Shift, Alt, Win, RCtrl, RShift, RAlt, CapsLock, NumLock,
          Num0–Num9, NumAdd, NumSubtract, NumMultiply, NumDivide, NumDecimal,
          Minus, Equals, Comma, Period, Slash, Semicolon, Quote, LBracket,
          RBracket, Backslash, Tilde, PrintScreen, Pause, Apps, VolumeUp,
          VolumeDown, VolumeMute, MediaPlay, MediaNext, MediaPrev, MediaStop,
          or any code such as vk0x41.

        MOUSE
          click                     left click at the cursor
          click right 640 360       right click at X Y
          click 640 360 x3          three clicks
          dclick 640 360            double-click
          rclick / mclick           right / middle click
          mdown left 100 100        press a button (left, right, middle, x1, x2)
          mup left 300 100          release a button
          move 800 400              move the cursor instantly
          move 800 400 300          move smoothly over 300 ms
          moverel 50 -20            move relative to the current position
          wheel 3 / wheel -3        scroll up / down (notches)
          hwheel 2                  scroll horizontally

        WAITS (milliseconds by default; suffixes ms, s, m, h)
          wait 500                  wait 500 ms
          wait 1.5s                 wait 1.5 s
          wait 300..900             random wait between 300 and 900 ms

        LOOPS AND CONDITIONS (close every block with end)
          repeat 10 … end           repeat 10 times
          repeat … end              forever (until F6, a limit or stop)
          while window "Notepad" … end
          while not pixel 10 20 #FFFFFF … end
          if pixel 100 200 #FF0000 15 … else … end
          if window "Chrome" … end
          break                     leave the current loop
          stop                      end the macro

          Conditions:
            pixel X Y #RRGGBB [tolerance 0–255, default 10]
            window "part of the active window title"
            not before a condition negates it

        WAITING AND WINDOWS
          waitpixel 100 200 #00FF00 10 timeout 30s
          waitwindow "Notepad" timeout 10s
          waituntil not pixel 5 5 #000000
          focus "Notepad"           activate a window by part of its title
          Without timeout the wait is endless. On timeout the macro stops.

        OTHER
          call "Another macro"      run another macro from the library
          status "Step 2"           show text in the status line

        RUNNING
          Choose Macro mode, a macro, repetitions (0 = endless), speed
          (200% = twice as fast) and wait variation (human-like timing).
          F6 starts/stops, Ctrl+Shift+F6 is the emergency stop.
          The Keys button gives each macro its own shortcut and repeat count:
          it starts the macro in any window, pressing it again stops it,
          another macro's key switches to that macro.
          Turn off a macro you do not need now there or in Settings:
          it cannot start and frees its key, but stays in the library,
          and call still runs it.
          The tray icon can also start macros and turn them off.
          If only mouse moves and pauses are left and you move the mouse,
          the macro ends at once.
          Click and time limits from Session settings also apply.
          Stopping releases every held key and button.
          Input aimed at Bench Auto Clicker windows is blocked.

        UNDO AND NAMES
          Ctrl+Z undoes any change, deleted steps included, and Ctrl+Y
          repeats it. The history is kept until the editor is closed.
          Renaming a macro updates call in the other macros.

        COPY AND PASTE
          In Steps, select steps (Shift/Ctrl+click, Ctrl+A for all),
          Ctrl+C copies, Ctrl+X cuts, Ctrl+V pastes after the selected step,
          in the same or another macro. Blocks are copied whole.
          Right-click a macro in the library: Copy the whole macro,
          Insert its steps (a copy) or Insert a call (call: later changes
          to that macro apply). Also in Insert → Another macro from the library.

        RECORDING
          Record → 3 seconds to switch windows → perform actions → F8.
          Or, while the editor is open, press F8 in the target window:
          recording starts at once. F8 again stops it.
          Shortcuts, holds, clicks, double-clicks, drags and scrolling
          become commands. The recording is inserted at the caret.
          In the editor, Insert → Wait for color under cursor adds a pixel
          check with the real screen color.
        """;
}
