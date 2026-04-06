# ClojureAsp

A minimal API built with [ClojureCLR](https://github.com/clojure/clojure-clr) and ASP.NET Core.

## Prerequisites

- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)
- [Potion](https://github.com/clojure/clojure-clr/wiki/Getting-started#installing-clojureclr-as-a-dotnet-tool) (ClojureCLR tool):
  ```
  dotnet tool install --global potion
  ```

## Setup

```bash
dotnet restore
```

## Run

```bash
dotnet run
```

The server starts at `http://localhost:5000`.

## API Endpoints

| Method | Path           | Description              |
|--------|----------------|--------------------------|
| GET    | `/`            | Welcome message          |
| GET    | `/items`       | List all items           |
| GET    | `/items/{id}`  | Get item by ID           |
| POST   | `/items`       | Create item (JSON body)  |
| DELETE | `/items/{id}`  | Delete item by ID        |
| GET    | `/healthz`     | Health check             |

## Example Requests

```bash
# Get welcome message
curl http://localhost:5000/

# List items
curl http://localhost:5000/items

# Create an item
curl -X POST http://localhost:5000/items -H "Content-Type: application/json" -d '{"name":"New task","done":false}'

# Delete an item
curl -X DELETE http://localhost:5000/items/1

# Health check
curl http://localhost:5000/healthz
```

## Project Structure

```
ClojureAsp/
├── ClojureAsp.csproj              # .NET project file
├── clojure_asp/
│   ├── main.cljr                  # Entry point
│   ├── routes.cljr                # API route definitions
│   └── interop/
│       ├── app.cljr               # WebApplication wrapper
│       └── http.cljr              # HTTP request/response bridge
└── README.md
```
