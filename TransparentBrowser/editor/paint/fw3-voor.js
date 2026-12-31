// Vóór miniPaint start: het mag niet zelf bestanden op de pc schrijven; bewaren loopt langs FreeW3.
for (const name of ['showOpenFilePicker', 'showSaveFilePicker', 'showDirectoryPicker']) { delete window[name]; window[name] = undefined; }
