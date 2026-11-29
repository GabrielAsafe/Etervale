#!/usr/bin/env python3
"""Trusted offline SQLite account transfer, using the compiled DevAccounts CLI."""
import os
from pathlib import Path
import subprocess
import tkinter as tk
from tkinter import filedialog, messagebox, simpledialog

ROOT = Path(__file__).resolve().parents[2]
PROJECT = ROOT / 'tools/PristonTale.DevAccounts'
if os.name == 'posix':
    os.umask(0o077)

app = tk.Tk()
app.title('Etervale — offline account transfer')
app.resizable(True, False)
frame = tk.Frame(app, padx=20, pady=16)
frame.pack(fill='both', expand=True)
entries = {}
for key, label, default in [('database', 'World database (SQLite)', str(ROOT / 'data/pristontale.db')), ('journal', 'World save journal directory', str(ROOT / 'Server/PristonTale.Server/bin/Release/net10.0/save-journal'))]:
    tk.Label(frame, text=label, anchor='w').pack(fill='x')
    row = tk.Frame(frame); row.pack(fill='x', pady=(3, 10))
    value = tk.StringVar(value=default); entries[key] = value
    tk.Entry(row, textvariable=value, width=68).pack(side='left', fill='x', expand=True)
    def browse(k=key):
        path = filedialog.askopenfilename(title='Select world database') if k == 'database' else filedialog.askdirectory(title='Select save journal directory')
        if path: entries[k].set(path)
    tk.Button(row, text='Browse…', command=browse).pack(side='left', padx=(6,0))
stopped = tk.BooleanVar(value=False)
tk.Checkbutton(frame, text='The world server is stopped; pending saves have been replayed.', variable=stopped, anchor='w').pack(fill='x', pady=(0,8))
tk.Label(frame, text='Import only trusted backups. Creates a new account; never overwrites existing data.', wraplength=540, justify='left').pack(fill='x', pady=(0,8))

def transfer(importing):
    try:
        database = Path(entries['database'].get()).expanduser().resolve(strict=True)
        if not database.is_file() or not stopped.get():
            raise ValueError('Stop the world and confirm before transferring.')
        journal_text = entries['journal'].get().strip()
        if not journal_text: raise ValueError('Specify the real save journal directory, even if it does not exist.')
        journal = Path(journal_text).expanduser().resolve()
        if journal.exists() and not journal.is_dir(): raise ValueError('Save journal must be a directory.')
        if importing and not messagebox.askyesno('Trusted import', 'Only import a backup from a world you control. Player-edited JSON is not trustworthy. Continue?'):
            return
        if importing:
            path = filedialog.askopenfilename(title='Import account backup', filetypes=[('JSON backup', '*.json'), ('All files', '*')])
        else:
            path = filedialog.asksaveasfilename(title='Export account backup', defaultextension='.json', filetypes=[('JSON backup', '*.json')])
        if not path: return
        account = simpledialog.askstring('Account', 'New destination account:' if importing else 'Source account:')
        if not account: return
        password = simpledialog.askstring('Password', 'New password:' if importing else 'Current password:', show='*')
        if not password: return
        if importing and simpledialog.askstring('Confirm password', 'Repeat new password:', show='*') != password:
            raise ValueError('Passwords do not match.')
        command = ['dotnet', 'run', '--project', str(PROJECT), '-c', 'Release', '--no-build', '--', 'transfer-import' if importing else 'transfer-export', account, path, str(journal), '--sqlite', str(database)]
        result = subprocess.run(command, input=password+'\n', text=True, capture_output=True, cwd=ROOT, timeout=90, check=False)
        if result.returncode: raise RuntimeError(result.stderr.strip() or 'Transfer failed. Build DevAccounts first.')
        messagebox.showinfo('Success', result.stdout.strip())
    except (OSError, ValueError, RuntimeError, subprocess.TimeoutExpired) as exc:
        messagebox.showerror('Transfer refused', str(exc))

buttons = tk.Frame(frame); buttons.pack(fill='x')
tk.Button(buttons, text='Export account…', command=lambda: transfer(False)).pack(side='left', expand=True, fill='x', padx=(0,4))
tk.Button(buttons, text='Import account…', command=lambda: transfer(True)).pack(side='left', expand=True, fill='x', padx=(4,0))
app.mainloop()
