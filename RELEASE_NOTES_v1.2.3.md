# Ferry v1.2.3

Save Outlook messages and attachments directly into Ferry folders.

- **Paste attachments.** Select one or more attachments in Outlook, press `Ctrl+C`, then press `Ctrl+V` in the destination folder or choose **Paste** from its background menu.
- **Save a whole message.** Copy a row from the Outlook message list and paste it into Ferry. The mail client supplies the file format.
- **Drop attachments.** Drag to the background in List or Grid to save in the current folder, or drop onto a child folder to save there.

No Outlook add-in or account setup is required. The source must provide Windows file data. Link-only attachments are excluded. The Shell handles virtual copies and name conflicts. Large transfers can briefly occupy the window. Ferry refreshes the list without automatically selecting virtual items.

## Upgrade

Close Ferry. Extract the portable ZIP and keep your existing `config\settings.json` to retain settings and To-Do entries. Windows 11 and .NET Framework 4.8 are required.

## 日本語

Outlookから添付ファイルとメール本体を貼り付けられるようになりました。添付ファイルは一覧の余白やフォルダーにもドラッグ＆ドロップできます。操作方法はZIP同梱の `OUTLOOK_TRANSFERS_JA.md` をご覧ください。
