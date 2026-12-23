# КТ 5–7. Интеграционные тесты eShopOnWeb

Тесты рассчитаны на [версию eShopOnWeb 4da8212](https://github.com/dotnet-architecture/eShopOnWeb/tree/4da8212117e87d808d4bbc7da6286fd2147ce606), .NET SDK 8 и отдельный SQL Server. Поместите каталог с файлами `KT567.csproj` и `StagedCatalogTests.cs` в `tests/KT567` клона eShopOnWeb. Проект использует зависимости из штатного `Directory.Packages.props`.

Задайте переменную окружения `KT567_SQL` со строкой соединения с тестовым SQL Server. Учётной записи нужны права на создание двух баз: `KT567Catalog` и `KT567Identity`. Приложение применяет миграции и заполняет каталог штатными тестовыми данными. Для чистого прогона используйте отдельный экземпляр SQL Server.

Из корня eShopOnWeb выполните сборку.

```sh
dotnet build tests/KT567/KT567.csproj
```

Запускайте этапы последовательно. `Work` задаёт номер работы, `Stage` — этап.

```sh
for work in 5 6 7; do
  for stage in 1 2 3; do
    dotnet test tests/KT567/KT567.csproj --no-build \
      --filter "Work=$work&Stage=$stage" \
      --logger "console;verbosity=detailed" \
      --logger "trx;LogFileName=kt$work-stage$stage.trx"
  done
done
```

| Работа | Этап 1 | Этап 2 | Этап 3 |
| --- | --- | --- | --- |
| КТ 5 | Razor и заглушка сервиса | Razor, реальный сервис и заглушки репозиториев | Витрина с SQL Server |
| КТ 6 | Репозиторий с SQL Server | Сервис, репозиторий и SQL Server | Витрина с SQL Server |
| КТ 7 | Пустое состояние витрины с заглушкой | Реальное сохранение корзины в SQL Server | Добавление товара и пустой фильтр через HTTP |

В проверенной версии два теста фиксируют дефекты через неуспешные утверждения: `RazorPaginationUsesUniqueIds` выявляет дублирующиеся идентификаторы кнопок, `RepositoryPaginationHasStableExplicitOrdering` — отсутствие сортировки по полю при пагинации. Остальные 10 тестов должны проходить на чистом стенде.
