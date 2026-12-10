# Smart Queue API

Kiçik xidmət mərkəzi üçün növbə idarəetmə API-si. Müştəri növbəyə yazılır, növbədə neçəinci olduğunu görür, operator növbəti müştərini çağırır, lazım olsa müştəri növbədən silinir.

## Texnologiyalar

- .NET 10, ASP.NET Core Web API (controller-lər)
- Entity Framework Core 10
- SQLite (fayl bazası, ayrıca server qurmaq lazım deyil)
- OpenAPI + Scalar (brauzerdə API sənədi və test interfeysi)
- xUnit + `WebApplicationFactory` (integration testlər)

## Layihənin strukturu

```
src/SmartQueue.Api
  Controllers/QueueController.cs   HTTP endpoint-lər
  Services/QueueService.cs         növbə məntiqi (/next daxil)
  Domain/Customer.cs               Customer modeli və QueueStatus
  Data/AppDbContext.cs             EF Core konteksti
  Data/Migrations/                 baza miqrasiyaları
  Contracts/QueueContracts.cs      request/response və xəta modelləri
tests/SmartQueue.Api.Tests         API üzərində integration testlər
```

## Necə işə salmaq

Lazım olan: [.NET 10 SDK](https://dotnet.microsoft.com/download).

```bash
git clone <repo-url>
cd SmartQueue
dotnet run --project src/SmartQueue.Api
```

API `http://localhost:5084` ünvanında açılır. Brauzerdə `http://localhost:5084/scalar` səhifəsində bütün endpoint-ləri görmək və yoxlamaq olar. OpenAPI faylı: `/openapi/v1.json`.

Baza ilk açılışda avtomatik yaranır və miqrasiyalar tətbiq olunur (`smartqueue.db`, `src/SmartQueue.Api` qovluğunda). Əl ilə heç nə etmək lazım deyil.

Testlər:

```bash
dotnet test
```

Hazır sorğular `src/SmartQueue.Api/SmartQueue.Api.http` faylındadır (VS Code REST Client, Rider və Visual Studio ilə işləyir).

## Database

SQLite seçilib ki, layihə əlavə quraşdırma olmadan bir komanda ilə işə düşsün. EF Core istifadə olunduğu üçün PostgreSQL və ya SQL Server-ə keçmək provayderi və connection string-i dəyişməklə olur.

`Customers` cədvəli:

| Sütun | Tip | Qeyd |
|---|---|---|
| `Id` | INTEGER, PK, AUTOINCREMENT | növbə sırası da bununla müəyyən olunur |
| `Name` | TEXT(100) | məcburi |
| `Status` | TEXT(20) | `Waiting`, `Serving`, `Completed` |
| `CreatedAt` | TEXT (UTC) | növbəyə yazılma vaxtı |
| `CalledAt` | TEXT (UTC), null | çağırılma vaxtı |
| `CompletedAt` | TEXT (UTC), null | xidmətin bitmə vaxtı |

`(Status, Id)` üzrə indeks var: "ilk gözləyən müştəri" və "neçəinci yerdədir" sorğuları onunla sürətli işləyir.

Növbə sırası `CreatedAt` ilə yox, `Id` ilə müəyyən olunur. `AUTOINCREMENT` id-nin həmişə artmasını təmin edir, eyni millisaniyədə gələn iki müştəri arasında qeyri-müəyyənlik olmur.

## Status axını

```
Waiting  --(/next)-->  Serving  --(növbəti /next)-->  Completed
```

Bir xidmət nöqtəsi nəzərdə tutulub: hər `/next` çağırışı növbəti müştərini `Serving` edir, əvvəl xidmət olunan müştəri isə `Completed` olur. Gözləyən yoxdursa heç nə dəyişmir və `404 QUEUE_EMPTY` qayıdır.

## API endpoint-lər

| Metod | Yol | Nə edir | Cavab |
|---|---|---|---|
| `POST` | `/api/queue` | Müştərini növbənin sonuna əlavə edir | `201` + müştəri, `400` |
| `GET` | `/api/queue` | Gözləyən müştərilər, növbə sırası ilə | `200` + siyahı |
| `GET` | `/api/queue?status=Serving` | İstənilən statusa görə siyahı | `200` + siyahı |
| `GET` | `/api/queue/{id}` | Müştəri və növbədəki yeri | `200`, `404` |
| `POST` | `/api/queue/next` | Növbəti müştərini çağırır | `200` + müştəri, `404` |
| `DELETE` | `/api/queue/{id}` | Müştərini növbədən silir | `204`, `404` |

### Nümunə

`POST /api/queue`

```json
{ "name": "Əli Məmmədov" }
```

Cavab `201 Created`:

```json
{
  "id": 3,
  "name": "Əli Məmmədov",
  "status": "Waiting",
  "createdAt": "2026-12-08T10:15:00Z",
  "calledAt": null,
  "completedAt": null,
  "position": 3
}
```

`position` müştərinin növbədə neçəinci olduğudur (1-dən başlayır). Yalnız `Waiting` statusunda dolu olur, digər hallarda `null`.

### Xətalar

Bütün xətalar eyni formatdadır:

```json
{
  "error": {
    "code": "VALIDATION_FAILED",
    "message": "Request is invalid.",
    "fields": { "name": ["Name is required."] }
  }
}
```

Kodlar: `VALIDATION_FAILED` (400), `CUSTOMER_NOT_FOUND` (404), `QUEUE_EMPTY` (404), `INTERNAL_ERROR` (500).

## /next: eyni müştərinin iki dəfə çağırılmasının qarşısı necə alınır

**Problem.** Sadə yazılış belədir: ilk `Waiting` müştərini oxu, sonra onu `Serving` et. İki operator eyni anda `/next` basanda hər iki sorğu eyni müştərini oxuya bilər (hələ heç biri yazmayıb) və hər ikisi onu çağırar.

**Həll.** Yoxlama bazanın özündə, iki qatda aparılır (`QueueService.CallNextAsync`):

1. **Şərtli UPDATE (atomik "claim").** Müştəri belə götürülür:

   ```sql
   UPDATE Customers
   SET Status = 'Serving', CalledAt = @now
   WHERE Id = @id AND Status = 'Waiting';
   ```

   Bir sətri yalnız bir sorğu `Waiting`-dən `Serving`-ə keçirə bilər. İkinci sorğu `0 rows affected` alır, yəni yarışı uduzub və o, növbəti gözləyən müştəriyə keçir. Beləliklə eyni müştəri iki dəfə qaytarıla bilməz.

2. **Tranzaksiya.** Bütün əməliyyat (növbəti müştərini götürmək + əvvəlkini `Completed` etmək) bir tranzaksiyada gedir. SQLite-da bu `BEGIN IMMEDIATE` olur: yazma kilidi əvvəldən alınır, paralel `/next` sorğuları bir-birinin ardınca icra olunur, hər zaman ən çoxu bir müştəri `Serving` statusunda qalır.

Kilid tətbiqin yaddaşında (`lock`, `SemaphoreSlim`) yox, bazada saxlanılır. Ona görə API bir neçə instansiyada işləsə də qoruma qüvvədə qalır.

**Yoxlanılıb.** `Concurrent_next_calls_never_serve_the_same_customer_twice` testi 30 müştəri yaradır və eyni anda 40 `/next` göndərir. Gözlənilən nəticə: 30 fərqli müştəri çağırılır, 10 sorğu `QUEUE_EMPTY` alır, sonda yalnız bir müştəri `Serving` olur. Qorumanı söndürüb (adi oxu + şərtsiz UPDATE) eyni testi işlədəndə 30 müştəriyə 40 uğurlu çağırış qayıdır, yəni test problemi həqiqətən tutur.

**Böyük sistemdə.** PostgreSQL-də eyni ideya bir sorğu ilə yazılır, çox operatorlu növbədə də bir-birini gözləmədən işləyir:

```sql
UPDATE customers SET status = 'Serving', called_at = now()
WHERE id = (
  SELECT id FROM customers
  WHERE status = 'Waiting'
  ORDER BY id
  LIMIT 1
  FOR UPDATE SKIP LOCKED
)
RETURNING *;
```

`SKIP LOCKED` başqa tranzaksiyanın artıq kilidlədiyi sətri ötürür, ona görə hər operator dərhal fərqli müştəri alır.
