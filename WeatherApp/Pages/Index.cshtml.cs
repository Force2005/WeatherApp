using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using System;
using System.Text.Json.Serialization;
using System.Net;
using System.Linq;

namespace WeatherApp.Pages
{
	public class IndexModel : PageModel
	{
		private readonly ILogger<IndexModel> _logger;
		private readonly IHttpClientFactory _clientFactory;
		private readonly IConfiguration _configuration;

		public IndexModel(ILogger<IndexModel> logger,
						 IHttpClientFactory clientFactory,
						 IConfiguration configuration)
		{
			_logger = logger;
			_clientFactory = clientFactory;
			_configuration = configuration;
		}

		public void OnGet()
		{
		}

		// опа а это у нас поисковик
		public async Task<IActionResult> OnGetWeatherByCityAsync(string city)
		{
			try
			{
				var apiKey = _configuration["WeatherApi:ApiKey"];

				if (string.IsNullOrEmpty(apiKey))
				{
					return BadRequest(new
					{
						error = "API ключ не настроен",
						message = "Пожалуйста, получите бесплатный API ключ на openweathermap.org и добавьте его в appsettings.json"
					});
				}

				// запросики запросики
				var url = $"https://api.openweathermap.org/data/2.5/weather" +
						 $"?q={Uri.EscapeDataString(city)}" +
						 $"&appid={apiKey}" +
						 $"&units=metric" +  
						 $"&lang=ru";        

				_logger.LogInformation($"Запрос погоды для города: {city}, URL: {url}");

				var client = _clientFactory.CreateClient();
				client.Timeout = TimeSpan.FromSeconds(10);

				var response = await client.GetAsync(url);

				if (response.IsSuccessStatusCode)
				{
					var jsonString = await response.Content.ReadAsStringAsync();
					var weatherData = JsonSerializer.Deserialize<WeatherData>(jsonString, new JsonSerializerOptions
					{
						PropertyNameCaseInsensitive = true
					});

					if (weatherData != null)
					{
						weatherData.Cod = 200;
						_logger.LogInformation($"Получена погода для {city}: {weatherData.Main?.Temp}°C");

						return new JsonResult(weatherData);
					}
					else
					{
						throw new Exception("Не удалось обработать данные о погоде");
					}
				}
				else
				{
					var errorContent = await response.Content.ReadAsStringAsync();
					_logger.LogError($"Ошибка API погоды: {response.StatusCode}, {errorContent}");

					// ошибки
					try
					{
						var errorData = JsonSerializer.Deserialize<OpenWeatherError>(errorContent);
						var errorMessage = errorData?.Message?.ToLower() ?? "";

						if (errorMessage.Contains("not found") || errorMessage.Contains("city not found"))
						{
							throw new Exception($"Город '{city}' не найден. Проверьте правильность написания.");
						}
						else if (errorMessage.Contains("invalid api key"))
						{
							throw new Exception("Неверный API ключ. Проверьте настройки.");
						}
						else
						{
							throw new Exception($"Ошибка OpenWeatherMap: {errorData?.Message ?? response.StatusCode.ToString()}");
						}
					}
					catch
					{
						throw new Exception($"Ошибка при запросе погоды: {response.StatusCode}");
					}
				}
			}
			catch (Exception ex)
			{
				_logger.LogError(ex, "Ошибка при получении погоды по городу");
				return BadRequest(new
				{
					error = "Ошибка при получении погоды",
					message = ex.Message
				});
			}
		}

		public async Task<IActionResult> OnGetWeatherByIpAsync()
		{
			try
			{
				var apiKey = _configuration["WeatherApi:ApiKey"];
				if (string.IsNullOrEmpty(apiKey))
				{
					return BadRequest(new
					{
						error = "API ключ не настроен",
						message = "Пожалуйста, получите бесплатный API ключ на openweathermap.org и добавьте его в appsettings.json"
					});
				}
				var ipAddress = GetUserIpAddress();

				_logger.LogInformation($"Определение местоположения для IP: {ipAddress}");
				var (latitude, longitude, cityName, country) = await GetLocationByIp(ipAddress);

				// легит корды
				return await GetRealWeather(latitude, longitude, cityName);
			}
			catch (Exception ex)
			{
				_logger.LogError(ex, "Ошибка при получении погоды");
				return BadRequest(new
				{
					error = "Ошибка при получении погоды",
					message = ex.Message
				});
			}
		}
		public async Task<IActionResult> OnGetWeatherAsync(double lat, double lon)
		{
			try
			{
				var apiKey = _configuration["WeatherApi:ApiKey"];

				if (string.IsNullOrEmpty(apiKey))
				{
					return BadRequest(new
					{
						error = "API ключ не настроен",
						message = "Пожалуйста, получите бесплатный API ключ на openweathermap.org"
					});
				}
				return await GetRealWeather(lat, lon, "Ваше местоположение");
			}
			catch (Exception ex)
			{
				_logger.LogError(ex, "Ошибка при получении погоды по координатам");
				return BadRequest(new
				{
					error = "Ошибка при получении погоды",
					message = ex.Message
				});
			}
		}
		private string GetUserIpAddress()
		{
			var forwardedFor = HttpContext.Request.Headers["X-Forwarded-For"].FirstOrDefault();
			if (!string.IsNullOrEmpty(forwardedFor))
			{
				var ips = forwardedFor.Split(',').Select(ip => ip.Trim()).ToList();
				return ips.FirstOrDefault() ?? HttpContext.Connection.RemoteIpAddress?.ToString();
			}
			var realIp = HttpContext.Request.Headers["X-Real-IP"].FirstOrDefault();
			if (!string.IsNullOrEmpty(realIp))
				return realIp;
			return HttpContext.Connection.RemoteIpAddress?.ToString() ?? "127.0.0.1";
		}
		private async Task<(double latitude, double longitude, string city, string country)> GetLocationByIp(string ipAddress)
		{
			if (ipAddress == "127.0.0.1" || ipAddress == "::1" || ipAddress == "localhost")
			{
				return (55.7558, 37.6173, "Москва", "Россия");
			}

			try
			{
				var client = _clientFactory.CreateClient();
				client.Timeout = TimeSpan.FromSeconds(5);
				client.DefaultRequestHeaders.UserAgent.ParseAdd("WeatherApp/1.0");

				var response = await client.GetAsync($"http://ip-api.com/json/{ipAddress}?fields=status,message,country,city,lat,lon");

				if (response.IsSuccessStatusCode)
				{
					var jsonString = await response.Content.ReadAsStringAsync();
					var location = JsonSerializer.Deserialize<IpApiResponse>(jsonString);

					if (location != null && location.Status == "success")
					{
						_logger.LogInformation($"Определено местоположение: {location.City}, {location.Country}");
						return (location.Latitude, location.Longitude, location.City, location.Country);
					}
				}
			}
			catch (Exception ex)
			{
				_logger.LogWarning(ex, $"Ошибка при определении местоположения по IP: {ipAddress}");
			}
			return (55.7558, 37.6173, "Москва", "Россия");
		}
		private async Task<IActionResult> GetRealWeather(double lat, double lon, string locationName)
		{
			try
			{
				var apiKey = _configuration["WeatherApi:ApiKey"];

				if (string.IsNullOrEmpty(apiKey))
				{
					throw new Exception("API ключ не настроен");
				}

				var url = $"https://api.openweathermap.org/data/2.5/weather" +
						 $"?lat={lat.ToString().Replace(',', '.')}" +
						 $"&lon={lon.ToString().Replace(',', '.')}" +
						 $"&appid={apiKey}" +
						 $"&units=metric" +  // градусы Цельсия
						 $"&lang=ru";        // русский язык

				_logger.LogInformation($"Запрос погоды: {url}");

				var client = _clientFactory.CreateClient();
				client.Timeout = TimeSpan.FromSeconds(10);

				var response = await client.GetAsync(url);

				if (response.IsSuccessStatusCode)
				{
					var jsonString = await response.Content.ReadAsStringAsync();
					var weatherData = JsonSerializer.Deserialize<WeatherData>(jsonString, new JsonSerializerOptions
					{
						PropertyNameCaseInsensitive = true
					});

					if (weatherData != null)
					{
						// тут был прикол с дублированием и я его пофиксил
						weatherData.Cod = 200;

						_logger.LogInformation($"Получена погода для {weatherData.Name}: {weatherData.Main?.Temp}°C");

						return new JsonResult(weatherData);
					}
					else
					{
						throw new Exception("Не удалось обработать данные о погоде");
					}
				}
				else
				{
					var errorContent = await response.Content.ReadAsStringAsync();
					_logger.LogError($"Ошибка API погоды: {response.StatusCode}, {errorContent}");
					try
					{
						var errorData = JsonSerializer.Deserialize<OpenWeatherError>(errorContent);
						throw new Exception($"Ошибка OpenWeatherMap: {errorData?.Message ?? response.StatusCode.ToString()}");
					}
					catch
					{
						throw new Exception($"Ошибка при запросе погоды: {response.StatusCode}");
					}
				}
			}
			catch (Exception ex)
			{
				_logger.LogError(ex, "Ошибка в GetRealWeather");
				throw;
			}
		}
	}
	public class OpenWeatherError
	{
		[JsonPropertyName("cod")]
		public string Cod { get; set; } = string.Empty;

		[JsonPropertyName("message")]
		public string Message { get; set; } = string.Empty;
	}
	public class IpApiResponse
	{
		[JsonPropertyName("status")]
		public string Status { get; set; } = string.Empty;

		[JsonPropertyName("message")]
		public string Message { get; set; } = string.Empty;

		[JsonPropertyName("country")]
		public string Country { get; set; } = string.Empty;

		[JsonPropertyName("city")]
		public string City { get; set; } = string.Empty;

		[JsonPropertyName("lat")]
		public double Latitude { get; set; }

		[JsonPropertyName("lon")]
		public double Longitude { get; set; }
	}
	public class WeatherData
	{
		[JsonPropertyName("coord")]
		public Coord Coord { get; set; } = new();

		[JsonPropertyName("weather")]
		public WeatherInfo[] Weather { get; set; } = Array.Empty<WeatherInfo>();

		[JsonPropertyName("main")]
		public MainData Main { get; set; } = new();

		[JsonPropertyName("wind")]
		public WindData Wind { get; set; } = new();

		[JsonPropertyName("clouds")]
		public CloudsData Clouds { get; set; } = new();

		[JsonPropertyName("sys")]
		public SysData Sys { get; set; } = new();

		[JsonPropertyName("name")]
		public string Name { get; set; } = string.Empty;

		[JsonPropertyName("cod")]
		public int Cod { get; set; }

		[JsonPropertyName("dt")]
		public long Dt { get; set; }

		[JsonPropertyName("timezone")]
		public int Timezone { get; set; }
	}

	public class Coord
	{
		[JsonPropertyName("lon")]
		public double Lon { get; set; }

		[JsonPropertyName("lat")]
		public double Lat { get; set; }
	}

	public class WeatherInfo
	{
		[JsonPropertyName("id")]
		public int Id { get; set; }

		[JsonPropertyName("main")]
		public string Main { get; set; } = string.Empty;

		[JsonPropertyName("description")]
		public string Description { get; set; } = string.Empty;

		[JsonPropertyName("icon")]
		public string Icon { get; set; } = string.Empty;
	}

	public class MainData
	{
		[JsonPropertyName("temp")]
		public double Temp { get; set; }

		[JsonPropertyName("feels_like")]
		public double FeelsLike { get; set; }

		[JsonPropertyName("temp_min")]
		public double TempMin { get; set; }

		[JsonPropertyName("temp_max")]
		public double TempMax { get; set; }

		[JsonPropertyName("pressure")]
		public int Pressure { get; set; }

		[JsonPropertyName("humidity")]
		public int Humidity { get; set; }

		[JsonPropertyName("sea_level")]
		public int SeaLevel { get; set; }

		[JsonPropertyName("grnd_level")]
		public int GrndLevel { get; set; }
	}

	public class WindData
	{
		[JsonPropertyName("speed")]
		public double Speed { get; set; }

		[JsonPropertyName("deg")]
		public int Deg { get; set; }

		[JsonPropertyName("gust")]
		public double Gust { get; set; }
	}

	public class CloudsData
	{
		[JsonPropertyName("all")]
		public int All { get; set; }
	}

	public class SysData
	{
		[JsonPropertyName("type")]
		public int Type { get; set; }

		[JsonPropertyName("id")]
		public int Id { get; set; }

		[JsonPropertyName("country")]
		public string Country { get; set; } = string.Empty;

		[JsonPropertyName("sunrise")]
		public long Sunrise { get; set; }

		[JsonPropertyName("sunset")]
		public long Sunset { get; set; }
	}
}
