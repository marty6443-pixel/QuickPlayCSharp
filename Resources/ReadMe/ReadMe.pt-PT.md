# Manual do Utilizador do GamePowerCenter (GPC)

## Apresentação

O GamePowerCenter (GPC), inspirado nos conceitos de design do QuickPlay, é uma plataforma para colecionar e gerir jogos. Permite organizar jogos Windows e jogos de vários emuladores, mantendo informações textuais e imagens de cada título. Foi concebido para suportar a maioria dos jogos Windows e emulados. O GPC não inclui jogos, emuladores ou outro software protegido por direitos de autor; esses ficheiros têm de ser obtidos pelo utilizador.

---

# 1. Interface do utilizador

A janela principal inclui a barra de comandos superior, a área de conteúdo central e a barra de estado inferior.

## 1.1 Barra de comandos superior

- **Executar jogo:** selecione um jogo e clique com o botão esquerdo para o iniciar com o emulador predefinido. O botão direito apresenta os emuladores disponíveis.
- **Analisar ROM:** analisa os ficheiros do jogo depois de configurar a plataforma.
- **Pesquisa por palavras-chave:** introduza termos e escolha um dos cinco âmbitos de pesquisa.
- **Modo de edição:** ative-o antes de alterar dados. **Bloquear dados** guarda as alterações; **Desistir** cancela a edição.
- **Limpar:** elimina todos os dados da plataforma selecionada. A operação não pode ser anulada após confirmação; faça primeiro uma cópia de segurança.
- **Definições e gestão do sistema:** acesso às definições e ferramentas de gestão do GPC.
- **Mudar de modo:** o modo predefinido é **Modo de dados**; também existe o **Modo de cartões**.
- **Ajuda:** descrições das funções, informações de configuração e estatísticas da coleção.

## 1.2 Área de conteúdo central

À esquerda encontra-se a árvore de plataformas, ao centro a tabela de informações dos jogos e à direita a área de imagens, organizada por separadores. O **Modo de cartões** apresenta cartões com texto breve e miniaturas, juntando as áreas central e direita. Em Full HD (FHD), cada página pode apresentar até 18 cartões numa grelha de 6 × 3.

### Estrutura predefinida da árvore

- **Favoritos:** guarde jogos preferidos ou frequentes para acesso rápido.
- **Todos os jogos:** reúne jogos de Arcade, consolas domésticas, consolas portáteis e PC.
- **Arcade:** destinado sobretudo a MAME e MAME Softlist. Recomenda-se colocar em **Consola doméstica** emuladores arcade antigos como Zinc, FinalBurn e Raine.
- **Consola doméstica:** organiza jogos de sistemas como NES e Super Nintendo.
- **Consola portátil:** organiza jogos como Game Boy.
- **PC:** organiza jogos DOS emulados e jogos Windows. São suportados atalhos, pelo que também pode adicionar jogos Steam e Epic.
- **Séries:** crie séries como Final Fantasy, Dragon Quest ou Castlevania. Cada jogo só pode pertencer a uma série.

## 1.3 Barra de estado inferior

Ao selecionar uma plataforma, são apresentadas informações básicas, como o número de jogos. As operações também apresentam mensagens de estado.

---

# 2. Como começar

## 2.1 Adicionar uma plataforma

Clique com o botão direito em **Arcade**, **Consola doméstica**, **Consola portátil** ou **PC** e escolha **Adicionar plataforma**. Introduza o nome, a pasta de análise predefinida e a extensão predefinida (por exemplo, `.zip`).

Coloque os ícones personalizados em `icons\platforms` na pasta do GPC. Clique em **Atualizar** para os disponibilizar na lista. **Nome da plataforma para pesquisa de imagens online** é utilizado para procurar imagens de plataformas através do LaunchBox. Termine com **Guardar**.

## 2.2 Adicionar um emulador

Clique com o botão direito na plataforma, escolha **Configurar emuladores** e clique em **Adicionar emulador**. Introduza o nome, o caminho do executável e os parâmetros de arranque predefinidos. Pode alterar a ordem de vários emuladores.

## 2.3 Definir pastas de imagens e manuais (recomendado, opcional)

Escolha **Configurar localizações de imagens e manuais** no menu da plataforma. Defina as pastas para cada tipo de imagem e para os manuais. Pode ainda definir uma imagem representativa e uma descrição da plataforma, apresentadas à direita quando não há um jogo selecionado.

## 2.4 Analisar ROM

Depois de configurar a plataforma e o emulador, clique em **Analisar ROM** e escolha o modo automático ou manual. Os jogos que ainda não constem da lista serão adicionados.

## 2.5 Editar dados do jogo

Clique em **Editar dados** para entrar no modo de edição. Recomenda-se adicionar primeiro os elementos necessários em **Gestão de tipos de jogo** e **Gestão de idiomas dos jogos**, dentro de **Definições e gestão do sistema**. No fim, clique em **Bloquear dados**.

## 2.6 Adicionar imagens

1. **Manualmente:** atribua à imagem o mesmo nome do ficheiro do jogo e coloque-a na pasta configurada.
2. **Arrastar e largar:** arraste a imagem para a área direita.
3. **Pesquisa online:** utilize a pesquisa de imagens online do GPC.

Só é apresentada uma imagem por jogo e por categoria de imagem.

## 2.7 Adicionar manuais

Arraste o manual PDF do jogo para a área de imagens à direita. O GPC cria automaticamente uma imagem da página de capa.

---

# 3. Notas importantes

- **Diferenças de configuração entre MAME, Raine, FBNeo e Softlist:** A criação e configuração destes módulos diferem das restantes plataformas. Os tipos de imagem predefinidos também podem não ser iguais. Siga o procedimento específico de cada módulo.
- **Criação das bases de dados de MAME, Raine e FBNeo:** Antes de analisar ROMs, execute **Analisar dados básicos** para criar a base de dados. Configure o executável principal e utilize o XML gerado por esse executável para criar a base de dados. Durante a análise do MAME, duas fontes de dados podem ficar em branco se não forem encontradas; nesse caso, não estarão disponíveis as informações de género e idioma dos jogos. Por fim, pode adicionar um ficheiro LST com títulos alternativos para obter nomes traduzidos.
- **Informações externas de MAME, Raine e FBNeo:** Pode configurar `mameinfo.dat` (exclusivo do MAME), `history.xml` e `command.dat`. Se algum ficheiro contiver informações sobre o jogo selecionado, estas serão apresentadas na área de imagens à direita.
- **Configuração do Softlist:** O primeiro nível do Softlist cria apenas categorias de jogos. Entre numa categoria e crie uma plataforma antes de analisar os jogos. Antes de configurar a plataforma, coloque os ficheiros XML correspondentes na pasta `hash` do diretório do MAME. O Softlist também permite analisar automaticamente, criar a estrutura das plataformas e analisar todas as ROMs. Abra **Analisar e analisar Softlist** e siga os passos **Analisar → Criar estrutura da plataforma → Analisar ROMs automaticamente**.
- **Imagens de disco e ferramentas externas:** Se um jogo necessitar de uma imagem de disco, configure o respetivo carregamento nas definições do emulador. O GPC também permite desmontar a imagem quando o jogo termina e escolher se pretende utilizar software que mapeia o joystick para o teclado.
- **Edição em lote dos dados dos jogos:** Selecione vários jogos e clique com o botão direito para alterar em lote o género, idioma, empresa, 18+, emulador de execução, tipo de suporte, estado de conclusão e série clássica.
- **Importar dados do QuickPlay:** Importe ficheiros INI exportados pelo QuickPlay para reutilizar os dados de texto existentes sem os voltar a introduzir.
- **Alterar o nome de uma plataforma:** Exporte primeiro a plataforma para um ZIP. Na árvore de plataformas predefinida, clique com o botão direito e selecione esse ZIP; introduza o novo nome para criar uma plataforma com o mesmo conteúdo. Confirme que a nova plataforma funciona corretamente antes de eliminar a original.
- **Gestão dos campos de dados dos jogos:** Em **Definições e gestão do sistema → Gestão de itens do modo Dados**, configure a apresentação, ocultação e ordem dos campos.
- **Dados básicos da plataforma:** O GPC valoriza os dados personalizados pelo utilizador. Execute regularmente **Criar dados básicos da plataforma** ou aceite a sua criação durante uma cópia de segurança. Assim, os dados personalizados podem ser restaurados automaticamente ao criar a estrutura de plataformas do Softlist ou ao analisar ROMs.
- **Cópia de segurança e restauro:** O GPC disponibiliza funções de cópia de segurança e restauro. Faça cópias regularmente para evitar perder a coleção devido a erros de dados ou acontecimentos inesperados.

---

# 4. Funcionalidades especiais

## 4.1 Vários idiomas

O GPC suporta chinês tradicional e simplificado, inglês, japonês, coreano, francês, alemão, espanhol, português e italiano. Altere o idioma em **Definições e gestão do sistema → Idioma da interface** e reinicie o GPC.

## 4.2 Grupos

No Modo de dados, selecione dois ou mais jogos para os agrupar. É útil quando um jogo tem vários ficheiros ou versões linguísticas. MAME e Softlist também podem criar grupos automaticamente após a análise. Por predefinição só aparece o contentor do grupo; **Expandir grupo** apresenta os jogos.

## 4.3 Cópia rápida de texto

Sem entrar no modo de edição, mantenha `Alt` premido e clique com o botão direito no texto da lista. Se for um caminho de ficheiro, o GPC copia apenas o nome do ficheiro, não o caminho completo.

## 4.4 Trocar o nome do jogo e a tradução

Recomenda-se usar inglês no nome do jogo para facilitar a pesquisa de informações e imagens online. Outros nomes podem ser introduzidos no campo **Tradução**.

1. **Troca automática pelo idioma do jogo:** troca a apresentação quando o idioma do jogo difere do idioma-alvo definido em **Gestão de nomes de jogos e definições de IA**.
2. **Troca forçada:** troca o nome e a tradução independentemente do idioma.

## 4.5 Tradução de títulos com IA

O GPC pode traduzir títulos automaticamente. Se o idioma do jogo diferir do idioma-alvo, clique com o botão direito no jogo e escolha **Pesquisar tradução**. Configure um modelo e uma chave API de Gemini, Groq ou OpenRouter; basta configurar um serviço. O idioma de destino é determinado pelo idioma do jogo na lista. As chaves API são cifradas através do Windows DPAPI e não são guardadas em texto simples.

## 4.6 Captura de ecrã do jogo

Durante o jogo, prima `Ctrl + Alt + C`. O GPC abre a imagem no visualizador definido em **Definições de programas de imagens e manuais**. Também pode guardar diretamente na pasta Title ou Screenshot do jogo; esta opção não suporta arquivos ZIP de imagens.

## 4.7 Tradução de capturas de ecrã

Prima `Ctrl + Alt + T` para capturar o ecrã e traduzir o texto. O idioma do jogo tem de ser diferente do idioma-alvo e é necessário configurar um modelo Gemini e uma chave API. Na parte inferior da configuração da plataforma pode definir o tamanho de referência do texto traduzido.

## 4.8 Tempo de jogo

Os jogos iniciados através do GPC são cronometrados e registados automaticamente. O tempo apresentado num grupo é a soma dos tempos de todos os jogos nele contidos.

## 4.9 Acompanhar jogos com vários processos de arranque

Alguns emuladores e jogos Windows iniciam primeiro um programa de lançamento diferente do processo ou janela que executa realmente o jogo. Isto pode afetar o acompanhamento, as capturas e as estatísticas de tempo. No Gestor de Tarefas do Windows, identifique a janela real do jogo e registe uma parte distintiva do nome.

**Jogos emulados:** nas definições do emulador, ative **O executável do emulador é um iniciador** e introduza o nome em **Nome real da janela do emulador**.

**Jogos Windows:** adicione `WndName="{nome da janela}"` às notas do jogo.

## 4.10 Forçar a apresentação da interface

Se as definições de acompanhamento estiverem incorretas ou ocorrer uma anomalia, a janela principal poderá não reaparecer após o jogo terminar. Clique com o botão direito no ícone do GPC na área de notificação do Windows e escolha **Forçar apresentação da UI**. Se utilizar esta função enquanto o jogo ainda está a decorrer, o GPC deixa de poder capturar, traduzir capturas e registar o tempo desse jogo.

## 4.11 Criar dados básicos da plataforma

MAME e Softlist já incluem dados básicos; as outras plataformas não. Depois de editar os jogos, utilize **Criar dados básicos da plataforma** para guardar os dados atuais. Mesmo que a plataforma seja limpa mais tarde, uma nova análise poderá restaurar os dados, incluindo os grupos.

## 4.12 Diagnóstico da integridade dos dados

Podem acumular-se erros ao adicionar, alterar ou eliminar dados. Esta função verifica a integridade e tenta reparar alguns erros identificáveis.

## 4.13 Procurar jogos semelhantes entre plataformas

Clique com o botão direito num jogo e escolha **Procurar jogos semelhantes entre plataformas**. O GPC muda para **Todos os jogos** e pesquisa com as palavras-chave do jogo original.

## 4.14 Regressar à plataforma original

Em **Todos os jogos**, clique com o botão direito num jogo e escolha **Regressar à plataforma XX** para voltar à plataforma a que pertence originalmente.

## 4.15 Estatísticas

As estatísticas incluem **Totais**, **Estatísticas de imagens e manuais** e **Top 10 do tempo de jogo**.

## 4.16 Indicador de imagens completas

Quando todos os tipos de imagem necessários estiverem reunidos, o GPC pode apresentar um círculo verde após o nome do ficheiro. Ative a opção em **Definições de programas de imagens e manuais**. Tipos que não pretende colecionar, como imagens 3D da caixa ou imagens promocionais, podem ser excluídos do cálculo.

## 4.17 Tipo de suporte do jogo

O campo **Tipo de suporte do jogo** disponibiliza quatro opções adicionais além da predefinida. Escolha a opção correspondente à sua coleção. Esta definição afeta os tipos de imagem apresentados à direita no Modo de dados, o indicador de completude e as estatísticas relacionadas.

---

## 4.18 Arrastar e largar

Ao arrastar uma imagem de jogo para a área de imagens, o GPC muda automaticamente o nome do ficheiro de acordo com o tipo de imagem da área de destino e copia-o para a pasta correta. Ao arrastar um manual PDF, o GPC muda o nome do ficheiro e copia-o para a pasta correta; também copia a primeira página para a apresentar como imagem de capa. Se não houver nenhum jogo selecionado, uma imagem arrastada para a área será tratada como imagem da plataforma ou da série e colocada na janela de definições para confirmação.

## 4.19 Criar descrições de plataformas com IA

Quando não existe nenhum jogo selecionado, clique com o botão direito na área de imagens e escolha **Pesquisar descrição da plataforma (série)** para criar uma descrição da plataforma ou da série com recurso a IA.

# 5. Feedback e suporte

Se encontrar problemas ou tiver sugestões de funcionalidades e melhorias, abra **Ajuda → Feedback e suporte** e selecione a opção adequada. O GPC é mantido e desenvolvido sobretudo por uma pessoa, pelo que as respostas e melhorias poderão demorar. Utilizadores experientes são convidados a participar nas discussões e a ajudar a comunidade.

Obrigado pelo apoio e pelo feedback sobre o GamePowerCenter!
