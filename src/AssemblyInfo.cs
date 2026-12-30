using System.Reflection;
using System.Runtime.InteropServices;

// Metadados do executavel. O csc.exe converte estes atributos no bloco
// VERSIONINFO do Win32 (o que aparece em Propriedades > Detalhes).
// Um binario SEM esses dados e um dos sinais de maior peso nos motores
// heuristicos do Windows Defender e do SmartScreen.
[assembly: AssemblyTitle("AutoInstall Smells Like Tech")]
[assembly: AssemblyDescription("Preparação automática de máquinas Windows 10 e 11: o técnico escolhe as etapas em uma tela só — Windows Update completo item a item com ping, velocidade, tempo estimado e reinicializações automáticas, preparo dos próprios instaladores (winget, cliente da Loja e catálogos de pacotes), instalação dos programas selecionados com escolha de disco e atualização geral com acompanhamento individual e proteção contra travamentos na Microsoft Store e no winget. Ao terminar, opção de manter desempenho máximo desligando apenas o monitor após 15 minutos.")]
[assembly: AssemblyProduct("AutoInstall Smells Like Tech")]
[assembly: AssemblyCompany("Smells Like Tech Informática")]
[assembly: AssemblyCopyright("Copyright (C) 2026 Maicon Nunes - Smells Like Tech Informática")]
[assembly: AssemblyTrademark("Smells Like Tech Informática - www.smellsliketech.com.br")]
[assembly: AssemblyConfiguration("Release")]
[assembly: AssemblyCulture("")]

[assembly: AssemblyVersion("2.9.0.0")]
[assembly: AssemblyFileVersion("2.9.0.0")]

[assembly: ComVisible(false)]
