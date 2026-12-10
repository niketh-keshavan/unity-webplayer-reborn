// UnityEngine shim: NetworkPlayer and WebCamDevice data structs (issue #181). Data only: no network or camera
// is opened. Values are set by the shim's internal code; a default instance has empty strings and zeros.

namespace UnityEngine
{
    /// <summary>A peer in a multiplayer session. Read-only data; compare with == or Equals.</summary>
    public struct NetworkPlayer
    {
        private readonly string _ipAddress;
        private readonly int _port;
        private readonly string _guid;
        private readonly string _externalIP;
        private readonly int _externalPort;

        internal NetworkPlayer(string ipAddress, int port, string guid, string externalIP, int externalPort)
        {
            _ipAddress = ipAddress ?? string.Empty;
            _port = port;
            _guid = guid ?? string.Empty;
            _externalIP = externalIP ?? string.Empty;
            _externalPort = externalPort;
        }

        /// <summary>IP address of the player.</summary>
        public string ipAddress { get { return _ipAddress ?? string.Empty; } }

        /// <summary>Port the player connected on.</summary>
        public int port { get { return _port; } }

        /// <summary>GUID of the player, used by the networking layer.</summary>
        public string guid { get { return _guid ?? string.Empty; } }

        /// <summary>External (NAT) IP address of the player.</summary>
        public string externalIP { get { return _externalIP ?? string.Empty; } }

        /// <summary>External (NAT) port of the player.</summary>
        public int externalPort { get { return _externalPort; } }

        /// <summary>Two players are equal when their address, port and GUID match. UNVERIFIED: the exact equality key.</summary>
        public bool Equals(NetworkPlayer other)
        {
            return ipAddress == other.ipAddress && port == other.port && guid == other.guid;
        }

        public override bool Equals(object obj)
        {
            return obj is NetworkPlayer other && Equals(other);
        }

        public override int GetHashCode()
        {
            return ipAddress.GetHashCode() ^ port ^ guid.GetHashCode();
        }

        /// <summary>Text form "ipAddress:port". UNVERIFIED format.</summary>
        public override string ToString()
        {
            return ipAddress + ":" + port;
        }

        public static bool operator ==(NetworkPlayer lhs, NetworkPlayer rhs)
        {
            return lhs.Equals(rhs);
        }

        public static bool operator !=(NetworkPlayer lhs, NetworkPlayer rhs)
        {
            return !lhs.Equals(rhs);
        }
    }

    /// <summary>A camera device reported by WebCamTexture.devices.</summary>
    public struct WebCamDevice
    {
        private readonly string _name;
        private readonly bool _isFrontFacing;

        internal WebCamDevice(string name, bool isFrontFacing)
        {
            _name = name ?? string.Empty;
            _isFrontFacing = isFrontFacing;
        }

        /// <summary>Name the device reports.</summary>
        public string name { get { return _name ?? string.Empty; } }

        /// <summary>True when the camera faces the user.</summary>
        public bool isFrontFacing { get { return _isFrontFacing; } }
    }
}
