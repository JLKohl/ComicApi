//Program.cs is like a javascript server.js
//it helps set up app, add middleware.
// define the routes and start the server.

//MySqlConnector gives access to MySqlConnection and 
//MySqlCommand. 
using MySqlConnector;
//lets Program.cs find the model classes
using ComicApi.Models;
using System.Runtime.CompilerServices;
using System.Security.Cryptography.X509Certificates;
using Google.Apis.Auth;
using System.Threading.Tasks;


var builder = WebApplication.CreateBuilder(args);
// variable for the connection string
var connectionString = builder.Configuration.GetConnectionString("Default");

// Add services to the container.
// Learn more about configuring OpenAPI at https://aka.ms/aspnet/openapi
builder.Services.AddOpenApi();

//adding CORS permission. The information 
//will not be able to print to the page if
//we do not add an AddPolicy 
builder.Services.AddCors(options =>
{
    options.AddPolicy("AllowComicSite", policy =>
        policy.WithOrigins("http://localhost:5173")
            .AllowAnyHeader()
            .AllowAnyMethod());

});

var app = builder.Build();

//Using the CORS allower
app.UseCors("AllowComicSite");

// bool IsAdmin(HttpRequest request)
// {
//     var header = request.Headers.Authorization.ToString();
//     return header == "Bearer dev-admin";
// }

async Task<bool> IsAdmin(HttpRequest request)
{
    var header = request.Headers.Authorization.ToString();
    if (!header.StartsWith("Bearer ")) return false;

    var token = header.Substring("Bearer ".Length);

    try
    {
        var payload = await GoogleJsonWebSignature.ValidateAsync(token,
            new GoogleJsonWebSignature.ValidationSettings
            {
                Audience = new[] { builder.Configuration["Google:ClientId"] }
            });

        return payload.Email == builder.Configuration["Google:AdminEmail"];
    }
    catch
    {
        return false; //returns false with bad or expired token
    }
}

//test for the admin route
app.MapGet("/admin/check", async (HttpRequest request) =>
{
    if (!await IsAdmin(request))
    {
        return Results.Unauthorized();
    }

    return Results.Ok("You are an admin!");

});

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseHttpsRedirection();

app.MapGet("/comics", async () =>
{
    using var connection = new MySqlConnection(connectionString);
    await connection.OpenAsync();

    using var cmd = new MySqlCommand("SELECT comic_id, title, description, episode, created_at FROM comics", connection);
    using var reader = await cmd.ExecuteReaderAsync();

    var comics = new List<Comic>();

    while (await reader.ReadAsync())
    {
        comics.Add(new Comic
        {
            //these get the information that is 
            // NOT NULLABLE so they just need reader.Get
            ComicId = reader.GetInt32("comic_id"),
            Title = reader.GetString("title"),
            //had to use IsDBNull on columns that can be null. 
            // IsDBNull uses a position number and GetOrdinal
            // gives us that number to use 
            Description = reader.IsDBNull(reader.GetOrdinal("description")) ? null : reader.GetString("description"),
            Episode = reader.IsDBNull(reader.GetOrdinal("episode")) ? null : reader.GetInt32("episode"),
            CreatedAt = reader.IsDBNull(reader.GetOrdinal("created_at")) ? null : reader.GetDateOnly("created_at")
        });
    }

    return comics;

});

app.MapPost("/comics", async (HttpRequest request, Comic comic) =>
{
    //checking for the token 
    if (!await IsAdmin(request))
    {
        return Results.Unauthorized();
    }

    //blocks bad data from getting into the database.
    if (string.IsNullOrWhiteSpace(comic.Title))
        return Results.BadRequest("Title is required.");

    //opening the connection to SQL
    using var connection = new MySqlConnection(connectionString);
    await connection.OpenAsync();

    //creating the insert command
    using var cmd = new MySqlCommand(
        "INSERT INTO comics (title, description, episode) VALUES (@title, @description, @episode)",
        connection
    );

    cmd.Parameters.AddWithValue("@title", comic.Title);
    cmd.Parameters.AddWithValue("@description", comic.Description);
    cmd.Parameters.AddWithValue("@episode", comic.Episode);


    //run, no reader because nothing comes back
    await cmd.ExecuteNonQueryAsync();

    comic.ComicId = (int)cmd.LastInsertedId;

    return Results.Created($"/comics/{comic.ComicId}", comic);


});

app.MapPut("/comics/{id}", async (HttpRequest request, Comic comic, int id) =>
{
    //checking for the token 
    if (!await IsAdmin(request))
    {
        return Results.Unauthorized();
    }

    //blocks bad data from getting into the database.
    if (string.IsNullOrWhiteSpace(comic.Title))
        return Results.BadRequest("Title is required.");

    //opening the connection to SQL
    using var connection = new MySqlConnection(connectionString);
    await connection.OpenAsync();

    //creating the update command
    using var cmd = new MySqlCommand(
        "UPDATE comics SET title = @title, description = @description, episode = @episode WHERE comic_id = @id",
        connection
    );
    cmd.Parameters.AddWithValue("@id", id);

    cmd.Parameters.AddWithValue("@title", comic.Title);
    cmd.Parameters.AddWithValue("@description", comic.Description);
    cmd.Parameters.AddWithValue("@episode", comic.Episode);


    //run, no reader because nothing comes back
    var rows = await cmd.ExecuteNonQueryAsync();

    if (rows == 0)
    {
        return Results.NotFound();
    }

    return Results.Ok($"Edited comic {id}");

});

app.MapGet("/comics/{id}", async (int id) =>
{
    using var connection = new MySqlConnection(connectionString);
    await connection.OpenAsync();

    using var cmd = new MySqlCommand(
        "SELECT comic_id, title, description, episode, created_at FROM comics WHERE comic_id = @id",
        connection
    );
    cmd.Parameters.AddWithValue("@id", id);

    //This variable holds the result of calling
    // ExecuteReaderAsync() on the cmd variable
    // The method will return a reader, which is 
    // a pointer that can move through the table 
    // one row at a time. The SQL code is also 
    // executed at this point because we used the method 
    // on cmd which contains the command we needed
    using var reader = await cmd.ExecuteReaderAsync();

    //ReadAsync() moves to the next row of the 
    // query's results. It returns true if there's 
    // a row, and false if the results are empty.
    if (await reader.ReadAsync())
    {
        var comic = new Comic
        {

            ComicId = reader.GetInt32("comic_id"),
            Title = reader.GetString("title"),
            Description = reader.IsDBNull(reader.GetOrdinal("description")) ? null : reader.GetString("description"),
            Episode = reader.IsDBNull(reader.GetOrdinal("episode")) ? null : reader.GetInt32("episode"),
            CreatedAt = reader.IsDBNull(reader.GetOrdinal("created_at")) ? null : reader.GetDateOnly("created_at")
        };

        return Results.Ok(comic);
    }

    return Results.NotFound();

});

//added a route for deleting comics
app.MapDelete("/comics/{id}", async (HttpRequest request, int id) =>
{
    if (!await IsAdmin(request))
    {
        return Results.Unauthorized();
    }

    using var connection = new MySqlConnection(connectionString);
    await connection.OpenAsync();

    using var cmd = new MySqlCommand(
        "DELETE FROM comics WHERE comic_id = @id",
        connection
    );

    cmd.Parameters.AddWithValue("@id", id);

    var rows = await cmd.ExecuteNonQueryAsync();

    if (rows == 0)
    {
        return Results.NotFound();
    }

    return Results.Ok($"Deleted comic {id}");
});
//this app.MapGet is getting all of the information individually
// and then giving the information together to the Client as a JSON
//so that we can have all of the information about the comics
// and what is attached to them
app.MapGet("/comics/{id}/details", async (int id) =>
{

    using var connection = new MySqlConnection(connectionString);
    await connection.OpenAsync();


    //this section is getting the comic
    using var comicCmd = new MySqlCommand(
        "SELECT comic_id, title, description, episode, created_at FROM comics WHERE comic_id = @id",
        connection
    );
    comicCmd.Parameters.AddWithValue("@id", id);

    //this part of the code is the 
    //package and holds the information
    // about the comics
    var details = new ComicDetails();

    //Using the block form of using so that 
    // the first reader will end and we can execute
    // more than one query inside of the MapGet. 
    //Connections can only have one reader open at a time.
    using (var reader = await comicCmd.ExecuteReaderAsync())
    {
        //if no comic was found we return
        // a not found
        if (!await reader.ReadAsync())
        {
            return Results.NotFound();
        }

        var comic = new Comic
        {
            ComicId = reader.GetInt32("comic_id"),
            Title = reader.GetString("title"),
            Description = reader.IsDBNull(reader.GetOrdinal("description")) ? null : reader.GetString("description"),
            Episode = reader.IsDBNull(reader.GetOrdinal("episode")) ? null : reader.GetInt32("episode"),
            CreatedAt = reader.IsDBNull(reader.GetOrdinal("created_at")) ? null : reader.GetDateOnly("created_at")
        };

        //adding the new comic details into
        // the comic details variable 
        details.Comic = comic;
    }

    //this section is getting the characters
    using var charCmd = new MySqlCommand(
        """
        SELECT characters.character_id, name, age, gender, characters.description, characters.created_at 
        FROM characters 
        JOIN comic_characters ON comic_characters.character_id = characters.character_id
        WHERE comic_characters.comic_id = @id
        """,
        connection
    );
    charCmd.Parameters.AddWithValue("@id", id);

    using (var reader = await charCmd.ExecuteReaderAsync())
    {
        //making a list of characters that go with the comic
        var characters = new List<Character>();

        //using a loop because we are making
        // a list of characters in each comic
        while (await reader.ReadAsync())
        {
            characters.Add(new Character
            {
                CharacterId = reader.GetInt32("character_id"),
                Name = reader.GetString("name"),
                Age = reader.IsDBNull(reader.GetOrdinal("age")) ? null : reader.GetInt32("age"),
                Gender = reader.IsDBNull(reader.GetOrdinal("gender")) ? null : reader.GetString("gender"),
                Description = reader.IsDBNull(reader.GetOrdinal("description")) ? null : reader.GetString("description"),
                CreatedAt = reader.IsDBNull(reader.GetOrdinal("created_at")) ? null : reader.GetDateOnly("created_at")
            });


            //adding the new character details into
            // the comic details variable 
            details.Characters = characters;
        }

    }

    //this section is getting the tags
    using var tagCmd = new MySqlCommand(
    """
        SELECT tags.tag_id, tag_name, tags.created_at 
        FROM tags 
        JOIN comic_tags ON comic_tags.tag_id = tags.tag_id
        WHERE comic_tags.comic_id = @id
        """,
    connection
);
    tagCmd.Parameters.AddWithValue("@id", id);

    using (var reader = await tagCmd.ExecuteReaderAsync())
    {
        //making a list of tags that go with the comic
        var tags = new List<Tag>();

        while (await reader.ReadAsync())
        {
            tags.Add(new Tag
            {
                TagId = reader.GetInt32("tag_id"),
                TagName = reader.GetString("tag_name"),
                CreatedAt = reader.IsDBNull(reader.GetOrdinal("created_at")) ? null : reader.GetDateOnly("created_at")
            });

            details.Tags = tags;
        }

    }


    return Results.Ok(details);

});

app.MapGet("/characters", async () =>
{
    using var connection = new MySqlConnection(connectionString);
    await connection.OpenAsync();

    using var cmd = new MySqlCommand("SELECT character_id, name, age, gender, description, created_at FROM characters", connection);
    using var reader = await cmd.ExecuteReaderAsync();

    var characters = new List<Character>();

    while (await reader.ReadAsync())
    {
        characters.Add(new Character
        {
            CharacterId = reader.GetInt32("character_id"),
            Name = reader.GetString("name"),
            Age = reader.IsDBNull(reader.GetOrdinal("age")) ? null : reader.GetInt32("age"),
            Gender = reader.IsDBNull(reader.GetOrdinal("gender")) ? null : reader.GetString("gender"),
            Description = reader.IsDBNull(reader.GetOrdinal("description")) ? null : reader.GetString("description"),
            CreatedAt = reader.IsDBNull(reader.GetOrdinal("created_at")) ? null : reader.GetDateOnly("created_at")
        });
    }

    return characters;

});

app.MapGet("/characters/{id}", async (int id) =>
{
    using var connection = new MySqlConnection(connectionString);
    await connection.OpenAsync();

    using var charCmd = new MySqlCommand(
        "SELECT character_id, name, age, gender, description, created_at FROM characters WHERE character_id = @id",
        connection
    );
    charCmd.Parameters.AddWithValue("@id", id);

    using var reader = await charCmd.ExecuteReaderAsync();

    if (await reader.ReadAsync())
    {
        var character = new Character
        {
            CharacterId = reader.GetInt32("character_id"),
            Name = reader.GetString("name"),
            Age = reader.IsDBNull(reader.GetOrdinal("age")) ? null : reader.GetInt32("age"),
            Gender = reader.IsDBNull(reader.GetOrdinal("gender")) ? null : reader.GetString("gender"),
            Description = reader.IsDBNull(reader.GetOrdinal("description")) ? null : reader.GetString("description"),
            CreatedAt = reader.IsDBNull(reader.GetOrdinal("created_at")) ? null : reader.GetDateOnly("created_at")
        };

        return Results.Ok(character);

    }

    return Results.NotFound();

});

//characture routes
app.MapPost("/characters", async (HttpRequest request, Character character) =>
{
    //checking for the token 
    if (!await IsAdmin(request))
    {
        return Results.Unauthorized();
    }

    //blocks bad data from getting into the database.
    if (string.IsNullOrWhiteSpace(character.Name))
        return Results.BadRequest("Name is required.");

    //opening the connection to SQL
    using var connection = new MySqlConnection(connectionString);
    await connection.OpenAsync();

    //creating the insert command
    using var cmd = new MySqlCommand(
        "INSERT INTO characters (name, age, gender, description) VALUES (@name, @age, @gender, @description)",
        connection
    );

    cmd.Parameters.AddWithValue("@name", character.Name);
    cmd.Parameters.AddWithValue("@age", character.Age);
    cmd.Parameters.AddWithValue("@gender", character.Gender);
    cmd.Parameters.AddWithValue("@description", character.Description);


    //run, no reader because nothing comes back
    await cmd.ExecuteNonQueryAsync();

    character.CharacterId = (int)cmd.LastInsertedId;

    return Results.Created($"/characters/{character.CharacterId}", character);


});

app.MapPut("/characters/{id}", async (HttpRequest request, Character character, int id) =>
{
    //checking for the token 
    if (!await IsAdmin(request))
    {
        return Results.Unauthorized();
    }

    //blocks bad data from getting into the database.
    if (string.IsNullOrWhiteSpace(character.Name))
        return Results.BadRequest("Name is required.");

    //opening the connection to SQL
    using var connection = new MySqlConnection(connectionString);
    await connection.OpenAsync();

    //creating the update command
    using var cmd = new MySqlCommand(
        "UPDATE characters SET name = @name, age = @age, gender = @gender, description = @description WHERE character_id = @id",
        connection
    );

    cmd.Parameters.AddWithValue("@id", id);
    cmd.Parameters.AddWithValue("@name", character.Name);
    cmd.Parameters.AddWithValue("@age", character.Age);
    cmd.Parameters.AddWithValue("@gender", character.Gender);
    cmd.Parameters.AddWithValue("@description", character.Description);



    //run, no reader because nothing comes back
    var rows = await cmd.ExecuteNonQueryAsync();

    if (rows == 0)
    {
        return Results.NotFound();
    }

    return Results.Ok($"Edited character {id}");

});

app.MapDelete("/characters/{id}", async (HttpRequest request, int id) =>
{
    if (!await IsAdmin(request))
    {
        return Results.Unauthorized();
    }

    using var connection = new MySqlConnection(connectionString);
    await connection.OpenAsync();

    using var cmd = new MySqlCommand(
        "DELETE FROM characters WHERE character_id = @id",
        connection
    );

    cmd.Parameters.AddWithValue("@id", id);

    var rows = await cmd.ExecuteNonQueryAsync();

    if (rows == 0)
    {
        return Results.NotFound();
    }

    return Results.Ok($"Deleted character {id}");
});

app.Run();


