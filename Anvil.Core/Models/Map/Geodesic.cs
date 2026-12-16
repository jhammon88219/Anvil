using System;

namespace Anvil.Models
{
	/// <summary>
	/// Distance and direction over the real shape of the Earth (the WGS84 ellipsoid, the one the map's places are given on):
	/// where you end up going a distance in a direction, and the distance and direction between two places. Vincenty's
	/// formulas, good to under a millimetre.
	/// </summary>
	/// <remarks>
	/// The radar's gates, its range rings and the range ruler all place themselves with this, so they agree with each other
	/// and with everything else on the map. A flat grid round the site (a fixed number of metres per degree) does not: in
	/// Oklahoma it is 3.7 km out at 230 km from the radar, and further out the further north the radar is.
	/// </remarks>
	public static class Geodesic
	{
		private const double EquatorMeters = 6378137;
		private const double Flattening = 1 / 298.257223563;
		private const double PoleMeters = EquatorMeters * (1 - Flattening);

		// Vincenty's second eccentricity squared.
		private const double Bulge = (EquatorMeters * EquatorMeters - PoleMeters * PoleMeters) / (PoleMeters * PoleMeters);

		private const int MaxSteps = 100;
		private const double Settled = 1e-12;

		/// <summary>
		/// The place <paramref name="meters"/> from a start, setting off at <paramref name="azimuth"/> (degrees clockwise from
		/// north). The longitude runs on past 180 rather than wrapping, so a shape round the start stays in one piece.
		/// </summary>
		public static (double Longitude, double Latitude) Destination(double latitude, double longitude, double azimuth, double meters)
		{
			var (sinAz, cosAz) = Math.SinCos(azimuth * Math.PI / 180);
			var tanU = (1 - Flattening) * Math.Tan(latitude * Math.PI / 180);
			var cosU = 1 / Math.Sqrt(1 + tanU * tanU);
			var sinU = tanU * cosU;
			var sigma1 = Math.Atan2(tanU, cosAz);
			var sinAlpha = cosU * sinAz;
			var cosSqAlpha = 1 - sinAlpha * sinAlpha;
			var (a, b) = Series(cosSqAlpha);

			var straight = meters / (PoleMeters * a);
			var sigma = straight;
			double sinSigma = 0, cosSigma = 1, cos2Mid = 0;
			for (var step = 0; step < MaxSteps; step++)
			{
				cos2Mid = Math.Cos(2 * sigma1 + sigma);
				(sinSigma, cosSigma) = Math.SinCos(sigma);
				var was = sigma;
				sigma = straight + Correction(b, sinSigma, cosSigma, cos2Mid);
				if (Math.Abs(sigma - was) < Settled) break;
			}

			var x = sinU * sinSigma - cosU * cosSigma * cosAz;
			var endLatitude = Math.Atan2(sinU * cosSigma + cosU * sinSigma * cosAz,
				(1 - Flattening) * Math.Sqrt(sinAlpha * sinAlpha + x * x));
			var lambda = Math.Atan2(sinSigma * sinAz, cosU * cosSigma - sinU * sinSigma * cosAz);
			var east = lambda - LongitudeLag(cosSqAlpha, sinAlpha, sigma, sinSigma, cosSigma, cos2Mid);
			return (longitude + east * 180 / Math.PI, endLatitude * 180 / Math.PI);
		}

		/// <summary>
		/// How far it is from one place to another in metres, and the direction to set off in (degrees clockwise from north,
		/// 0 up to 360). Not a number for two places on almost exactly opposite sides of the Earth, where there is no one answer.
		/// </summary>
		public static (double Azimuth, double Meters) Between(double fromLatitude, double fromLongitude, double toLatitude, double toLongitude)
		{
			var east = Math.IEEERemainder(toLongitude - fromLongitude, 360) * Math.PI / 180;
			var (sinU1, cosU1) = Reduced(fromLatitude);
			var (sinU2, cosU2) = Reduced(toLatitude);

			var lambda = east;
			for (var step = 0; step < MaxSteps; step++)
			{
				var (sinLambda, cosLambda) = Math.SinCos(lambda);
				var across = cosU2 * sinLambda;
				var along = cosU1 * sinU2 - sinU1 * cosU2 * cosLambda;
				var sinSigma = Math.Sqrt(across * across + along * along);
				if (sinSigma == 0) return (0, 0);
				var cosSigma = sinU1 * sinU2 + cosU1 * cosU2 * cosLambda;
				var sigma = Math.Atan2(sinSigma, cosSigma);
				var sinAlpha = cosU1 * cosU2 * sinLambda / sinSigma;
				var cosSqAlpha = 1 - sinAlpha * sinAlpha;
				// Along the equator cosSqAlpha is 0, and so is the term it divides.
				var cos2Mid = cosSqAlpha > 1e-15 ? cosSigma - 2 * sinU1 * sinU2 / cosSqAlpha : 0;

				var was = lambda;
				lambda = east + LongitudeLag(cosSqAlpha, sinAlpha, sigma, sinSigma, cosSigma, cos2Mid);
				if (Math.Abs(lambda - was) >= Settled) continue;

				var (a, b) = Series(cosSqAlpha);
				var meters = PoleMeters * a * (sigma - Correction(b, sinSigma, cosSigma, cos2Mid));
				var azimuth = Math.Atan2(across, along) * 180 / Math.PI;
				return (azimuth < 0 ? azimuth + 360 : azimuth, meters);
			}
			return (double.NaN, double.NaN);
		}

		private static (double Sin, double Cos) Reduced(double latitude)
		{
			var tan = (1 - Flattening) * Math.Tan(latitude * Math.PI / 180);
			var cos = 1 / Math.Sqrt(1 + tan * tan);
			return (tan * cos, cos);
		}

		// Vincenty's A and B.
		private static (double A, double B) Series(double cosSqAlpha)
		{
			var u = cosSqAlpha * Bulge;
			return (1 + u / 16384 * (4096 + u * (-768 + u * (320 - 175 * u))), u / 1024 * (256 + u * (-128 + u * (74 - 47 * u))));
		}

		// Vincenty's delta sigma.
		private static double Correction(double b, double sinSigma, double cosSigma, double cos2Mid) =>
			b * sinSigma * (cos2Mid + b / 4 * (cosSigma * (-1 + 2 * cos2Mid * cos2Mid)
				- b / 6 * cos2Mid * (-3 + 4 * sinSigma * sinSigma) * (-3 + 4 * cos2Mid * cos2Mid)));

		// How far the longitude on the ellipsoid trails the one on the helper sphere.
		private static double LongitudeLag(double cosSqAlpha, double sinAlpha, double sigma, double sinSigma, double cosSigma, double cos2Mid)
		{
			var c = Flattening / 16 * cosSqAlpha * (4 + Flattening * (4 - 3 * cosSqAlpha));
			return (1 - c) * Flattening * sinAlpha
				* (sigma + c * sinSigma * (cos2Mid + c * cosSigma * (-1 + 2 * cos2Mid * cos2Mid)));
		}
	}
}
