Attribute VB_Name = "VerifyConstants"
' Проверка числовых значений enum'ов CorelDRAW, которые LayoutPlugin
' использует через позднее связывание (src/LayoutPlugin.Core/Corel/CorelConst.cs).
'
' Как запустить (один раз, на машине с CorelDRAW 2022):
'   1. В CorelDRAW: Инструменты > Макросы > Редактор макросов (Alt+F11)
'   2. Файл > Импорт файла... > выбрать этот .bas
'   3. Поставить курсор в VerifyLayoutPluginConstants, нажать F5
'   4. Сверить значения из окна с CorelConst.cs; при расхождении — поправить CorelConst.cs
'
' Если какая-то константа не скомпилируется («Variable not defined») —
' сообщить имя, подберём правильное.

Sub VerifyLayoutPluginConstants()
    Dim s As String
    s = "cdrMillimeter = " & cdrMillimeter & vbCrLf
    s = s & "cdrCDR = " & cdrCDR & vbCrLf
    s = s & "cdrDXF = " & cdrDXF & vbCrLf
    s = s & "cdrSelection (cdrExportRange) = " & cdrSelection & vbCrLf
    s = s & "pdfPageRange (pdfExportRange) = " & pdfPageRange
    Debug.Print s
    MsgBox s, vbInformation, "LayoutPlugin - константы CorelDRAW"
End Sub
